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
using ErsatzTV.Infrastructure.Data;
using ErsatzTV.Infrastructure.Extensions;
using ErsatzTV.Infrastructure.Scheduling;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using CommandResult = CliWrap.CommandResult;
using PlayoutItem = ErsatzTV.Core.Domain.PlayoutItem;

namespace ErsatzTV.Application.Playouts;

public partial class SyncNextPlayoutHandler(
    IPlayoutItemConverter playoutItemConverter,
    IFileSystem fileSystem,
    ILocalFileSystem localFileSystem,
    IDbContextFactory<TvContext> dbContextFactory,
    IChannelFallbackSlateService fallbackSlateService,
    ILogger<SyncNextPlayoutHandler> logger)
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

        List<PlayoutItem> playoutItems = await dbContext.PlayoutItems
            .AsNoTracking()
            .Where(i => i.Playout.Channel.Number == (mirrorChannelNumber ?? channelNumber))
            .IncludeForNextPlayout()
            .AsSplitQuery()
            .ToListAsync(cancellationToken);

        logger.LogDebug("Located {Count} local playout items", playoutItems.Count);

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

        playoutItems.Sort((a, b) => a.StartOffset.CompareTo(b.StartOffset));

        if (fallbackMediaItems.Count > 0)
        {
            int daysToBuild = await dbContext.Playouts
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

            List<PlayoutItem> newPlayoutItems = [];
            int fallbackIndex = 0;

            if (playoutItems.Count == 0)
            {
                DateTimeOffset gapStart = now.AddMinutes(-10);
                FillGap(gapStart, targetEnd, fallbackMediaItems, ref fallbackIndex, newPlayoutItems);
            }
            else
            {
                DateTimeOffset finish = now;
                if (finish < playoutItems[0].StartOffset)
                {
                    FillGap(finish, playoutItems[0].StartOffset, fallbackMediaItems, ref fallbackIndex, newPlayoutItems);
                    finish = playoutItems[0].StartOffset;
                }
                else
                {
                    finish = playoutItems[0].FinishOffset;
                }

                foreach (PlayoutItem playoutItem in playoutItems)
                {
                    if (finish < playoutItem.StartOffset)
                    {
                        FillGap(finish, playoutItem.StartOffset, fallbackMediaItems, ref fallbackIndex, newPlayoutItems);
                    }

                    if (playoutItem.FinishOffset > finish)
                    {
                        finish = playoutItem.FinishOffset;
                    }

                    newPlayoutItems.Add(playoutItem);
                }

                if (finish < targetEnd)
                {
                    FillGap(finish, targetEnd, fallbackMediaItems, ref fallbackIndex, newPlayoutItems);
                }
            }

            playoutItems = newPlayoutItems;
        }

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
                        var graphics = BuildGraphicsLayers(channel);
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

    public static List<GraphicsLayer> BuildGraphicsLayers(Channel channel)
    {
        if (channel.Mode == ChannelMode.Radio || channel.ScreenLayout?.Elements == null || channel.ScreenLayout.Elements.Count == 0)
        {
            return null;
        }

        var list = new List<GraphicsLayer>();
        foreach (ScreenLayoutElement el in channel.ScreenLayout.Elements.OrderBy(e => e.ZIndex))
        {
            list.Add(ChannelConfigConverter.ToGraphicsLayerStatic(el));
        }

        return list;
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

    private void CleanOldVersions(
        string playoutRoot,
        string currentLinkPath,
        int keepVersions = 2,
        TimeSpan? gracePeriod = null)
    {
        gracePeriod ??= TimeSpan.FromMinutes(5);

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
