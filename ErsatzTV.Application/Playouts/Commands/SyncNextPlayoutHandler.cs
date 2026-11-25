using System.Globalization;
using System.IO.Abstractions;
using System.Runtime.InteropServices;
using System.Text;
using CliWrap;
using ErsatzTV.Application.Streaming;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Filler;
using ErsatzTV.Core.Extensions;
using ErsatzTV.Core.Interfaces.Metadata;
using ErsatzTV.Core.Interfaces.Scheduling;
using ErsatzTV.Core.Interfaces.Streaming;
using ErsatzTV.Core.Next;
using ErsatzTV.Core.Scheduling;
using ErsatzTV.Infrastructure.Data;
using ErsatzTV.Infrastructure.Extensions;
using ErsatzTV.Infrastructure.Scheduling;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using CommandResult = CliWrap.CommandResult;
using Playout = ErsatzTV.Core.Domain.Playout;
using PlayoutItem = ErsatzTV.Core.Domain.PlayoutItem;

namespace ErsatzTV.Application.Playouts;

public partial class SyncNextPlayoutHandler(
    IPlayoutItemConverter playoutItemConverter,
    IFileSystem fileSystem,
    ILocalFileSystem localFileSystem,
    IDbContextFactory<TvContext> dbContextFactory,
    IChannelFallbackSlateService fallbackSlateService,
    ILogger<SyncNextPlayoutHandler> logger,
    IChannelStreamingReevaluator channelStreamingReevaluator = null,
    ICustomPageRenderer customPageRenderer = null)
    : IRequestHandler<SyncNextPlayout>
{
    [LibraryImport("libc", EntryPoint = "rename", SetLastError = true)]
    private static partial int Rename(
        [MarshalAs(UnmanagedType.LPUTF8Str)]
        string oldpath,
        [MarshalAs(UnmanagedType.LPUTF8Str)]
        string newpath
    );

    public async Task Handle(SyncNextPlayout request, CancellationToken cancellationToken)
    {
        // gen new folder name
        string versionFolderName = DateTimeOffset.Now.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);

        string channelFolder = fileSystem.Path.Combine(FileSystemLayout.NextPlayoutsFolder, request.ChannelNumber);
        string versionFolder = fileSystem.Path.Combine(channelFolder, versionFolderName);

        logger.LogDebug("versioned playout folder is {Folder}", versionFolder);

        localFileSystem.EnsureFolderExists(versionFolder);
        fileSystem.Directory.CreateDirectory(versionFolder);

        await WriteAllJsonTo(request.ChannelNumber, versionFolder, cancellationToken);

        string currentFolder = fileSystem.Path.Combine(channelFolder, "current");

        try
        {
            if (!TryRemoveCurrentFolder(currentFolder))
            {
                return;
            }

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                var stdErrBuffer = new StringBuilder();
                CommandResult command = await Cli.Wrap("cmd.exe")
                    .WithArguments(["/c", "mklink", "/j", "current", versionFolderName])
                    .WithWorkingDirectory(channelFolder)
                    .WithStandardErrorPipe(PipeTarget.ToStringBuilder(stdErrBuffer))
                    .WithValidation(CommandResultValidation.None)
                    .ExecuteAsync(cancellationToken);

                if (!command.IsSuccess)
                {
                    logger.LogError("Failed to link current playout JSON folder: {Error}", stdErrBuffer);
                }
            }
            else
            {
                string tempLink = fileSystem.Path.Combine(
                    FileSystemLayout.NextPlayoutsFolder,
                    request.ChannelNumber,
                    fileSystem.Path.GetRandomFileName());

                try
                {
                    fileSystem.File.CreateSymbolicLink(tempLink, versionFolderName);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    logger.LogError(
                        ex,
                        "Failed to link current playout JSON folder; the config folder must support symlinks");
                    return;
                }

                if (Rename(tempLink, currentFolder) != 0)
                {
                    int errno = Marshal.GetLastPInvokeError();
                    logger.LogError(
                        "Failed to link current playout JSON folder: {Error}",
                        Marshal.GetPInvokeErrorMessage(errno));
                    fileSystem.File.Delete(tempLink);
                }
            }
        }
        finally
        {
            // each sync adds a version folder; clean up even if linking fails
            CleanOldVersions(channelFolder, currentFolder);
        }

        if (channelStreamingReevaluator != null)
        {
            await channelStreamingReevaluator.ReevaluateChannelIfNeeded(request.ChannelNumber, cancellationToken);
        }
    }

    private bool TryRemoveCurrentFolder(string currentFolder)
    {
        bool isWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

        if (!Directory.Exists(currentFolder))
        {
            // mklink fails on an existing file; unix renames over it
            if (isWindows && File.Exists(currentFolder))
            {
                logger.LogWarning(
                    "Expected junction at {Folder} but found a file; replacing it",
                    currentFolder);

                try
                {
                    File.Delete(currentFolder);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    logger.LogError(ex, "Failed to remove file at {Folder}", currentFolder);
                    return false;
                }
            }

            return true;
        }

        var dirInfo = new DirectoryInfo(currentFolder);
        if (dirInfo.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            // unix atomically renames the new symlink over the old one
            if (isWindows)
            {
                dirInfo.Delete();
            }

            return true;
        }

        // copying app data (explorer, backups, cp -L) turns links into real folders
        logger.LogWarning(
            "Expected {LinkKind} at {Folder} but found a real directory; replacing it",
            isWindows ? "junction" : "symlink",
            currentFolder);

        try
        {
            dirInfo.Delete(recursive: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "Failed to remove real directory at {Folder}", currentFolder);
            return false;
        }
    }

    private async Task WriteAllJsonTo(string channelNumber, string targetFolder, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        TimeSpan playoutOffset = TimeSpan.Zero;
        string mirrorChannelNumber = null;
        Option<Channel> maybeChannel = await dbContext.Channels
            .AsNoTracking()
            .Include(c => c.Artwork)
            .Include(c => c.FFmpegProfile)
                .ThenInclude(ff => ff.Resolution)
            .Include(c => c.FallbackSlate)
            .Include(c => c.MirrorSourceChannel)
                .ThenInclude(m => m.FallbackSlate)
            .Include(c => c.ScreenLayout)
                .ThenInclude(sl => sl.Elements)
            .SingleOrDefaultAsync(c => c.Number == channelNumber, cancellationToken)
            .Map(Optional);

        foreach (Channel channel in maybeChannel)
        {
            if (channel.PlayoutSource == ChannelPlayoutSource.Mirror && channel.MirrorSourceChannelId != null)
            {
                mirrorChannelNumber = channel.MirrorSourceChannel?.Number;
                playoutOffset = channel.PlayoutOffset ?? TimeSpan.Zero;
            }
        }

        List<Playout> channelPlayouts = await dbContext.Playouts
            .AsNoTracking()
            .Where(p => p.Channel.Number == (mirrorChannelNumber ?? channelNumber))
            .Where(p => p.IsEnabled)
            .Include(p => p.CalendarRules)
            .Include(p => p.ScreenLayout)
                .ThenInclude(sl => sl.Elements)
            .Include(p => p.ProgramSchedule)
                .ThenInclude(ps => ps.Items)
                    .ThenInclude(psi => psi.ScreenLayout)
                        .ThenInclude(sl => sl.Elements)
            .ToListAsync(cancellationToken);

        List<PlayoutItem> rawPlayoutItems = await dbContext.PlayoutItems
            .AsNoTracking()
            .Where(i => i.Playout.Channel.Number == (mirrorChannelNumber ?? channelNumber))
            .Where(i => i.Playout.IsEnabled)
            .IncludeForNextPlayout()
            .AsSplitQuery()
            .ToListAsync(cancellationToken);

        logger.LogDebug("Located {Count} local playout items", rawPlayoutItems.Count);

        Channel channelForFallback = null;
        foreach (Channel channel in maybeChannel)
        {
            channelForFallback = channel;
            if (channel.FallbackSlate == null && channel.MirrorSourceChannel?.FallbackSlate != null)
            {
                channelForFallback = channel.MirrorSourceChannel;
            }
        }

        List<MediaItem> fallbackMediaItems = [];
        if (channelForFallback?.FallbackSlate != null &&
            channelForFallback.FallbackSlate.Mode != FallbackSlateMode.Disabled)
        {
            fallbackMediaItems = await fallbackSlateService.GetFallbackMediaItems(channelForFallback, cancellationToken);
        }

        int daysToBuild = channelPlayouts.Count > 0
            ? channelPlayouts.Max(p => p.DaysToBuild)
            : await dbContext.Playouts
                .AsNoTracking()
                .Where(p => p.Channel.Number == (mirrorChannelNumber ?? channelNumber))
                .Select(p => p.DaysToBuild)
                .FirstOrDefaultAsync(cancellationToken);

        if (daysToBuild <= 0)
        {
            daysToBuild = 2;
        }

        DateTimeOffset now = DateTimeOffset.Now;
        DateTimeOffset targetEnd = now.AddDays(daysToBuild);

        DateTimeOffset rangeStart = now.AddMinutes(-10);
        if (rawPlayoutItems.Count > 0)
        {
            DateTimeOffset minStart = rawPlayoutItems.Min(i => (DateTimeOffset)i.StartOffset);
            if (minStart < rangeStart)
            {
                rangeStart = minStart;
            }
        }

        DateTimeOffset rangeEnd = targetEnd;
        if (rawPlayoutItems.Count > 0)
        {
            DateTimeOffset maxFinish = rawPlayoutItems.Max(i => (DateTimeOffset)i.FinishOffset);
            if (maxFinish > rangeEnd)
            {
                rangeEnd = maxFinish;
            }
        }

        List<PlayoutItem> playoutItems = ConsolidateChannelTimeline(
            channelPlayouts,
            rawPlayoutItems,
            fallbackMediaItems,
            rangeStart,
            rangeEnd,
            fileSystem);

        foreach (IGrouping<DateTime, PlayoutItem> group in playoutItems.GroupBy(pi => pi.StartOffset.Date)
                     .Where(g => g.Any()))
        {
            var first = group.First();
            var last = group.Last();

            string fileName = fileSystem.Path.Combine(
                targetFolder,
                $"{first.StartOffset.ToUnixTimeMilliseconds()}_{last.FinishOffset.ToUnixTimeMilliseconds()}.json");

            var playout = new Core.Next.Playout { Version = NextConstants.PlayoutVersion, Items = [] };
            foreach (PlayoutItem playoutItem in group)
            {
                Option<Core.Next.PlayoutItem> maybeNextPlayoutItem = await playoutItemConverter.ToNext(
                    maybeChannel,
                    playoutOffset,
                    playoutItem,
                    Option<List<Subtitle>>.None,
                    shouldLogMessages: false,
                    cancellationToken);

                foreach (var nextPlayoutItem in maybeNextPlayoutItem)
                {
                    foreach (Channel channel in maybeChannel)
                    {
                        Playout itemPlayout = playoutItem.Playout ??
                            channelPlayouts.FirstOrDefault(p => p.Id == playoutItem.PlayoutId);

                        ProgramScheduleItem scheduleItem = null;
                        if (itemPlayout?.ProgramSchedule?.Items != null && itemPlayout.ProgramSchedule.Items.Count > 0)
                        {
                            scheduleItem = itemPlayout.ProgramSchedule.Items.FirstOrDefault(psi => psi.ScreenLayout != null);
                        }

                        var graphics = BuildGraphicsLayers(channel, itemPlayout, scheduleItem, customPageRenderer);
                        if (graphics != null && graphics.Count > 0)
                        {
                            nextPlayoutItem.Graphics = graphics;
                        }
                    }

                    playout.Items.Add(nextPlayoutItem);
                }
            }

            await fileSystem.File.WriteAllTextAsync(fileName, Core.Next.Serialize.ToJson(playout), cancellationToken);
        }
    }

    public static ScreenLayout ResolveEffectiveLayout(
        ProgramScheduleItem scheduleItem,
        Playout playout,
        Channel channel)
    {
        if (channel?.Mode == ChannelMode.Radio)
        {
            return null;
        }

        if (scheduleItem?.ScreenLayout != null)
        {
            return scheduleItem.ScreenLayout;
        }

        if (playout?.ScreenLayout != null)
        {
            return playout.ScreenLayout;
        }

        if (channel?.ScreenLayout != null)
        {
            return channel.ScreenLayout;
        }

        return null;
    }

    public static List<GraphicsLayer> BuildGraphicsLayers(
        ScreenLayout layout,
        ICustomPageRenderer customPageRenderer = null)
    {
        if (layout?.Elements == null || layout.Elements.Count == 0)
        {
            return null;
        }

        var list = new List<GraphicsLayer>();
        foreach (ScreenLayoutElement el in layout.Elements.OrderBy(e => e.ZIndex))
        {
            GraphicsLayer layer = ChannelConfigConverter.ToGraphicsLayerStatic(el, customPageRenderer: customPageRenderer);
            if (layer != null)
            {
                list.Add(layer);
            }
        }

        return list.Count > 0 ? list : null;
    }

    public static List<GraphicsLayer> BuildGraphicsLayers(
        Channel channel,
        Playout playout = null,
        ProgramScheduleItem scheduleItem = null,
        ICustomPageRenderer customPageRenderer = null)
    {
        if (channel?.Mode == ChannelMode.Radio)
        {
            return null;
        }

        ScreenLayout layout = ResolveEffectiveLayout(scheduleItem, playout, channel);
        return BuildGraphicsLayers(layout, customPageRenderer);
    }

    public static List<PlayoutItem> ConsolidateChannelTimeline(
        IReadOnlyList<Playout> channelPlayouts,
        IReadOnlyList<PlayoutItem> rawPlayoutItems,
        List<MediaItem> fallbackMediaItems,
        DateTimeOffset rangeStart,
        DateTimeOffset rangeEnd,
        IFileSystem fileSystem = null)
    {
        var validPlayouts = (channelPlayouts ?? Array.Empty<Playout>())
            .Where(p => p != null && p.IsEnabled && (!p.CompletedAt.HasValue || p.CompletedAt.Value > rangeStart))
            .ToList();

        var result = new List<PlayoutItem>();
        int fallbackIndex = 0;

        if (validPlayouts.Count == 0)
        {
            if (fallbackMediaItems != null && fallbackMediaItems.Count > 0 && rangeStart < rangeEnd)
            {
                FillGap(rangeStart, rangeEnd, fallbackMediaItems, ref fallbackIndex, result);
            }

            return result;
        }

        var playoutDict = validPlayouts.ToDictionary(p => p.Id);

        // Associar itens aos playouts caso não estejam carregados (necessário para cálculo de limite de PlayOnce)
        var itemsByPlayout = (rawPlayoutItems ?? Array.Empty<PlayoutItem>())
            .GroupBy(i => i.PlayoutId)
            .ToDictionary(g => g.Key, g => g.ToList());

        foreach (Playout p in validPlayouts)
        {
            if ((p.Items == null || p.Items.Count == 0) && itemsByPlayout.TryGetValue(p.Id, out var pItemsList))
            {
                p.Items = pItemsList;
            }
        }

        // 1. Obter todas as janelas efetivas de todos os playouts válidos
        var allEffectiveWindows = new List<(Playout Playout, PlayoutWindow Window)>();
        foreach (Playout playout in validPlayouts)
        {
            IReadOnlyList<PlayoutWindow> eff = ChannelScheduleResolver.GetEffectiveWindows(
                playout,
                validPlayouts,
                rangeStart,
                rangeEnd);

            foreach (PlayoutWindow w in eff)
            {
                if (w.End > rangeStart && w.Start < rangeEnd)
                {
                    allEffectiveWindows.Add((playout, w));
                }
            }
        }

        allEffectiveWindows = allEffectiveWindows.OrderBy(w => w.Window.Start).ToList();

        // 2. Extrair os segmentos dos itens dentro de cada janela efetiva
        var segments = new List<PlayoutItem>();
        var itemsList = rawPlayoutItems ?? (IReadOnlyList<PlayoutItem>)Array.Empty<PlayoutItem>();

        for (int i = 0; i < allEffectiveWindows.Count; i++)
        {
            var (playout, window) = allEffectiveWindows[i];

            // Localizar a próxima janela efetiva de OUTRO playout iniciando após a janela atual
            DateTimeOffset? nextOtherWindowStart = null;
            for (int k = i + 1; k < allEffectiveWindows.Count; k++)
            {
                if (allEffectiveWindows[k].Playout.Id != playout.Id && allEffectiveWindows[k].Window.Start >= window.Start)
                {
                    nextOtherWindowStart = allEffectiveWindows[k].Window.Start;
                    break;
                }
            }

            var pItems = itemsList
                .Where(it => (it.PlayoutId != 0 ? it.PlayoutId == playout.Id : it.Playout == playout)
                             && it.StartOffset < window.End && it.FinishOffset > window.Start)
                .OrderBy(it => it.StartOffset)
                .ToList();

            for (int j = 0; j < pItems.Count; j++)
            {
                PlayoutItem item = pItems[j];
                DateTimeOffset segStart = item.StartOffset > window.Start ? item.StartOffset : window.Start;
                DateTimeOffset segFinish;

                if (playout.WindowEndBehavior == PlayoutWindowEndBehavior.CortarNoHorario)
                {
                    segFinish = item.FinishOffset < window.End ? item.FinishOffset : window.End;
                }
                else
                {
                    segFinish = item.FinishOffset;
                    if (nextOtherWindowStart.HasValue && segFinish > nextOtherWindowStart.Value)
                    {
                        segFinish = nextOtherWindowStart.Value;
                    }
                }

                if (segFinish > rangeEnd)
                {
                    segFinish = rangeEnd;
                }

                if (j + 1 < pItems.Count && segFinish > pItems[j + 1].StartOffset)
                {
                    segFinish = pItems[j + 1].StartOffset;
                }

                if (segStart < segFinish)
                {
                    TimeSpan startTrim = segStart > item.StartOffset ? (segStart - item.StartOffset) : TimeSpan.Zero;
                    TimeSpan inPoint = item.InPoint + startTrim;
                    TimeSpan outPoint = inPoint + (segFinish - segStart);

                    if (IsLocalFileMissing(item, fileSystem))
                    {
                        if (fallbackMediaItems != null && fallbackMediaItems.Count > 0)
                        {
                            FillGap(segStart, segFinish, fallbackMediaItems, ref fallbackIndex, segments);
                        }
                    }
                    else
                    {
                        var consolidatedItem = new PlayoutItem
                        {
                            Id = item.Id,
                            PlayoutId = item.PlayoutId != 0 ? item.PlayoutId : playout.Id,
                            Playout = playoutDict.GetValueOrDefault(item.PlayoutId) ?? item.Playout ?? playout,
                            MediaItemId = item.MediaItemId,
                            MediaItem = item.MediaItem,
                            Start = segStart.UtcDateTime,
                            Finish = segFinish.UtcDateTime,
                            InPoint = inPoint,
                            OutPoint = outPoint,
                            FillerKind = item.FillerKind,
                            GuideGroup = item.GuideGroup,
                            CustomTitle = item.CustomTitle
                        };

                        segments.Add(consolidatedItem);
                    }
                }
            }
        }

        // Ordenar segmentos consolidados por StartOffset
        segments = segments.OrderBy(s => s.StartOffset).ToList();

        // Evitar sobreposição de segmentos adjacentes
        for (int s = 0; s < segments.Count - 1; s++)
        {
            if (segments[s].FinishOffset > segments[s + 1].StartOffset)
            {
                DateTimeOffset adjustedFinish = segments[s + 1].StartOffset;
                if (adjustedFinish > segments[s].StartOffset)
                {
                    segments[s].Finish = adjustedFinish.UtcDateTime;
                    segments[s].OutPoint = segments[s].InPoint + (adjustedFinish - segments[s].StartOffset);
                }
            }
        }
        segments = segments.Where(s => s.FinishOffset > s.StartOffset).ToList();

        // 3. Preencher lacunas com fallback
        if (fallbackMediaItems != null && fallbackMediaItems.Count > 0)
        {
            if (segments.Count == 0)
            {
                FillGap(rangeStart, rangeEnd, fallbackMediaItems, ref fallbackIndex, result);
            }
            else
            {
                DateTimeOffset cursor = rangeStart;
                if (cursor < segments[0].StartOffset)
                {
                    FillGap(cursor, segments[0].StartOffset, fallbackMediaItems, ref fallbackIndex, result);
                    cursor = segments[0].StartOffset;
                }
                else
                {
                    cursor = segments[0].FinishOffset;
                }

                foreach (PlayoutItem seg in segments)
                {
                    if (cursor < seg.StartOffset)
                    {
                        FillGap(cursor, seg.StartOffset, fallbackMediaItems, ref fallbackIndex, result);
                    }

                    result.Add(seg);
                    if (seg.FinishOffset > cursor)
                    {
                        cursor = seg.FinishOffset;
                    }
                }

                if (cursor < rangeEnd)
                {
                    FillGap(cursor, rangeEnd, fallbackMediaItems, ref fallbackIndex, result);
                }
            }
        }
        else
        {
            result.AddRange(segments);
        }

        return result;
    }

    private static void FillGap(
        DateTimeOffset gapStart,
        DateTimeOffset gapFinish,
        List<MediaItem> fallbackMediaItems,
        ref int fallbackIndex,
        List<PlayoutItem> destination)
    {
        if (gapFinish <= gapStart || fallbackMediaItems.Count == 0)
        {
            return;
        }

        DateTimeOffset current = gapStart;
        while (current < gapFinish)
        {
            MediaItem mediaItem = fallbackMediaItems[fallbackIndex % fallbackMediaItems.Count];
            fallbackIndex++;

            TimeSpan duration;
            bool isImage = mediaItem is Image;
            if (isImage)
            {
                TimeSpan remaining = gapFinish - current;
                duration = remaining < TimeSpan.FromSeconds(30) ? remaining : TimeSpan.FromSeconds(30);
            }
            else
            {
                TimeSpan fullDuration = mediaItem.GetDurationForPlayout();
                if (fullDuration <= TimeSpan.Zero)
                {
                    fullDuration = TimeSpan.FromSeconds(30);
                }

                TimeSpan remaining = gapFinish - current;
                duration = fullDuration < remaining ? fullDuration : remaining;
            }

            if (duration <= TimeSpan.Zero)
            {
                break;
            }

            DateTimeOffset itemFinish = current + duration;

            var playoutItem = new PlayoutItem
            {
                MediaItemId = mediaItem.Id,
                MediaItem = mediaItem,
                Start = current.UtcDateTime,
                Finish = itemFinish.UtcDateTime,
                FillerKind = FillerKind.Fallback,
                InPoint = TimeSpan.Zero,
                OutPoint = isImage ? TimeSpan.Zero : duration
            };

            destination.Add(playoutItem);
            current = itemFinish;
        }
    }

    public static bool IsLocalFileMissing(PlayoutItem item, IFileSystem fileSystem)
    {
        if (item == null)
        {
            return false;
        }

        if (item is DynamicPlayoutItem)
        {
            return false;
        }

        if (item.MediaItem is RemoteStream)
        {
            return false;
        }

        MediaItem mediaItem = item.MediaItem;
        if (mediaItem == null)
        {
            return false;
        }

        MediaVersion version = mediaItem.GetHeadVersion();
        if (version?.MediaFiles == null || version.MediaFiles.Count == 0)
        {
            return false;
        }

        MediaFile file = version.MediaFiles.FirstOrDefault();
        if (file == null)
        {
            return false;
        }

        // Fontes remotas (Plex, Jellyfin, Emby) possuem fallback para streaming HTTP via API
        if (file is PlexMediaFile ||
            mediaItem is JellyfinEpisode ||
            mediaItem is JellyfinMovie ||
            mediaItem is EmbyEpisode ||
            mediaItem is EmbyMovie)
        {
            return false;
        }

        string path = file.Path;
        if (string.IsNullOrWhiteSpace(path))
        {
            return true;
        }

        return fileSystem != null ? !fileSystem.File.Exists(path) : !File.Exists(path);
    }

    private void CleanOldVersions(
        string playoutRoot,
        string currentLinkPath,
        int keepVersions = 2,
        TimeSpan? gracePeriod = null)
    {
        gracePeriod ??= TimeSpan.FromMinutes(5);

        if (!Directory.Exists(playoutRoot))
        {
            return;
        }

        string currentResolvedPath = null;
        if (Directory.Exists(currentLinkPath))
        {
            currentResolvedPath = Path.GetFullPath(
                Path.Combine(
                    Path.GetDirectoryName(currentLinkPath) ?? "",
                    Directory.ResolveLinkTarget(currentLinkPath, true)?.FullName ?? ""
                ));
        }

        var directories = Directory.GetDirectories(playoutRoot)
            .Select(d => new DirectoryInfo(d))
            .Where(d => long.TryParse(d.Name, out _))
            .OrderByDescending(d => d.Name)
            .ToList();

        int keptCount = 0;

        foreach (var dir in directories)
        {
            string fullDir = dir.FullName;

            if (fullDir.Equals(currentResolvedPath, StringComparison.OrdinalIgnoreCase))
            {
                keptCount++;
                continue;
            }

            if (keptCount < keepVersions)
            {
                keptCount++;
                continue;
            }

            if (DateTime.Now - dir.LastWriteTime < gracePeriod)
            {
                continue;
            }

            try
            {
                dir.Delete(recursive: true);
                logger.LogDebug("Cleaned up old playout version: {Folder}", dir.Name);
            }
            catch (IOException)
            {
                // ignore errors; will be cleaned up next time through
                logger.LogDebug("Skipping busy folder: {Folder}", dir.Name);
            }
        }
    }
}
