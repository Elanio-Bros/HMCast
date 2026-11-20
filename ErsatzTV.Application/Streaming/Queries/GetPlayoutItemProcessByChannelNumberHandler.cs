using CliWrap;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Filler;
using ErsatzTV.Core.Errors;
using ErsatzTV.Core.Extensions;
using ErsatzTV.Core.FFmpeg.Engine;
using ErsatzTV.Core.Interfaces.FFmpeg;
using ErsatzTV.Core.Interfaces.Scheduling;
using ErsatzTV.Core.Interfaces.Streaming;
using ErsatzTV.Core.Scheduling;
using ErsatzTV.Core.Streaming;
using ErsatzTV.Core.FFmpeg.Engine.State;
using ErsatzTV.Infrastructure.Data;
using ErsatzTV.Infrastructure.Extensions;
using ErsatzTV.Infrastructure.Scheduling;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ErsatzTV.Core.FFmpeg;

namespace ErsatzTV.Application.Streaming;

public class GetPlayoutItemProcessByChannelNumberHandler : FFmpegProcessHandler<GetPlayoutItemProcessByChannelNumber>
{
    private readonly IExternalJsonPlayoutItemProvider _externalJsonPlayoutItemProvider;
    private readonly IFFmpegProcessService _ffmpegProcessService;
    private readonly ILogger<GetPlayoutItemProcessByChannelNumberHandler> _logger;
    private readonly IMusicVideoCreditsGenerator _musicVideoCreditsGenerator;
    private readonly IDynamicPlayoutItemService _dynamicPlayoutItemService;
    private readonly ISongVideoGenerator _songVideoGenerator;
    private readonly IChannelFallbackSlateService _channelFallbackSlateService;
    private readonly IScreenLayoutEngine _screenLayoutEngine;
    private readonly IChannelPreCacheService _channelPreCacheService;
    private readonly IPlayoutCalendarEvaluator _playoutCalendarEvaluator;
    private readonly bool _isDebugNoSync;

    public GetPlayoutItemProcessByChannelNumberHandler(
        IDbContextFactory<TvContext> dbContextFactory,
        IFFmpegProcessService ffmpegProcessService,
        IExternalJsonPlayoutItemProvider externalJsonPlayoutItemProvider,
        ISongVideoGenerator songVideoGenerator,
        IMusicVideoCreditsGenerator musicVideoCreditsGenerator,
        IDynamicPlayoutItemService dynamicPlayoutItemService,
        IChannelFallbackSlateService channelFallbackSlateService,
        IScreenLayoutEngine screenLayoutEngine,
        IChannelPreCacheService channelPreCacheService,
        IPlayoutCalendarEvaluator playoutCalendarEvaluator,
        ILogger<GetPlayoutItemProcessByChannelNumberHandler> logger)
        : base(dbContextFactory)
    {
        _ffmpegProcessService = ffmpegProcessService;
        _externalJsonPlayoutItemProvider = externalJsonPlayoutItemProvider;
        _songVideoGenerator = songVideoGenerator;
        _musicVideoCreditsGenerator = musicVideoCreditsGenerator;
        _dynamicPlayoutItemService = dynamicPlayoutItemService;
        _channelFallbackSlateService = channelFallbackSlateService;
        _screenLayoutEngine = screenLayoutEngine;
        _channelPreCacheService = channelPreCacheService;
        _playoutCalendarEvaluator = playoutCalendarEvaluator;
        _logger = logger;

#if DEBUG_NO_SYNC
        _isDebugNoSync = true;
#else
        _isDebugNoSync = false;
#endif
    }

    protected override async Task<Either<BaseError, PlayoutItemProcessModel>> GetProcess(
        TvContext dbContext,
        GetPlayoutItemProcessByChannelNumber request,
        Channel channel,
        string ffmpegPath,
        string ffprobePath,
        CancellationToken cancellationToken)
    {
        DateTimeOffset now = request.Now;

        List<Playout> channelPlayouts = null;
        Option<Playout> activePlayout = Option<Playout>.None;

        Either<BaseError, PlayoutItemWithPath> maybePlayoutItem;

        if (request.ForceFallback)
        {
            _logger.LogInformation("ForceFallback requested for channel {ChannelNumber}", channel.Number);
            maybePlayoutItem = Left<BaseError, PlayoutItemWithPath>(new UnableToLocatePlayoutItem());
            goto ResolveFallbackSlateDirect;
        }

        // HMCast 3.0 (T11.21): Sintonia Instantânea Zero-Delay (< 200ms) direto da memória (RAM) com validação temporal
        Option<PreCachedChannelSession> preCached = channel.IdleBehavior == ChannelIdleBehavior.PreCache
            ? _channelPreCacheService.GetPreCachedSession(channel.Number, now)
            : Option<PreCachedChannelSession>.None;

        if (preCached.IsSome)
        {
            var session = (PreCachedChannelSession)preCached;
            DateTimeOffset nowUtc = now.ToUniversalTime();
            if (nowUtc >= session.ItemStart.ToUniversalTime() && nowUtc < session.Until.ToUniversalTime() && !string.IsNullOrWhiteSpace(session.MediaFilePath))
            {
                _logger.LogInformation(
                    "Channel {ChannelNumber} pre-cache HIT: streaming directly from RAM with seek {Seek}",
                    channel.Number,
                    session.CurrentSeek);
                maybePlayoutItem = Right<BaseError, PlayoutItemWithPath>(new PlayoutItemWithPath(session.CurrentItem, session.MediaFilePath));
                goto SkipDbPlayoutItemQuery;
            }
            else
            {
                _channelPreCacheService.Invalidate(channel.Number);
            }
        }

        if (channel.IdleBehavior == ChannelIdleBehavior.PreCache)
        {
            _logger.LogInformation(
                "Channel {ChannelNumber} pre-cache MISS: falling back to database query",
                channel.Number);
        }

        int targetChannelId = channel.MirrorSourceChannelId ?? channel.Id;
        channelPlayouts = await dbContext.Playouts
            .AsNoTracking()
            .Include(p => p.CalendarRules)
            .Where(p => p.ChannelId == targetChannelId)
            .ToListAsync(cancellationToken);

        activePlayout = _playoutCalendarEvaluator.SelectActivePlayout(channelPlayouts, now);

        if (activePlayout.IsNone)
        {
            _logger.LogWarning(
                "No active playout found for channel {ChannelNumber} at {Now} according to calendar rules",
                channel.Number,
                now);
            maybePlayoutItem = Left<BaseError, PlayoutItemWithPath>(new UnableToLocatePlayoutItem());
        }
        else
        {
            var playout = (Playout)activePlayout;
            int activePlayoutId = playout.Id;
            maybePlayoutItem = await dbContext.PlayoutItems
                .AsNoTracking()
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Episode).EpisodeMetadata)
                .ThenInclude(em => em.Subtitles)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Episode).MediaVersions)
                .ThenInclude(mv => mv.MediaFiles)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Episode).MediaVersions)
                .ThenInclude(mv => mv.Streams)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Episode).Season)
                .ThenInclude(s => s.Show)
                .ThenInclude(s => s.ShowMetadata)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Movie).MovieMetadata)
                .ThenInclude(mm => mm.Subtitles)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Movie).MediaVersions)
                .ThenInclude(mv => mv.MediaFiles)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Movie).MediaVersions)
                .ThenInclude(mv => mv.Streams)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as MusicVideo).MusicVideoMetadata)
                .ThenInclude(mvm => mvm.Subtitles)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as MusicVideo).MusicVideoMetadata)
                .ThenInclude(mvm => mvm.Artists)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as MusicVideo).MusicVideoMetadata)
                .ThenInclude(mvm => mvm.Studios)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as MusicVideo).MusicVideoMetadata)
                .ThenInclude(mvm => mvm.Directors)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as MusicVideo).MediaVersions)
                .ThenInclude(mv => mv.MediaFiles)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as MusicVideo).MediaVersions)
                .ThenInclude(mv => mv.Streams)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as MusicVideo).Artist)
                .ThenInclude(mv => mv.ArtistMetadata)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as OtherVideo).OtherVideoMetadata)
                .ThenInclude(ovm => ovm.Subtitles)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as OtherVideo).MediaVersions)
                .ThenInclude(ov => ov.MediaFiles)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as OtherVideo).MediaVersions)
                .ThenInclude(ov => ov.Streams)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Song).MediaVersions)
                .ThenInclude(mv => mv.MediaFiles)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Song).MediaVersions)
                .ThenInclude(mv => mv.Streams)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Song).SongMetadata)
                .ThenInclude(sm => sm.Artwork)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Image).MediaVersions)
                .ThenInclude(mv => mv.MediaFiles)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Image).MediaVersions)
                .ThenInclude(mv => mv.Streams)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Image).ImageMetadata)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as RemoteStream).MediaVersions)
                .ThenInclude(mv => mv.MediaFiles)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as RemoteStream).MediaVersions)
                .ThenInclude(mv => mv.Streams)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as RemoteStream).RemoteStreamMetadata)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => mi.MediaSkips)
                .ForPlayoutAndTime(activePlayoutId, now)
                .Map(o => o.ToEither<BaseError>(new UnableToLocatePlayoutItem()))
                .BindT(item => _dynamicPlayoutItemService.ValidatePlayoutItemPath(dbContext, item, cancellationToken));

            // HMCast 3.0 (T11.21): No caso de miss, se achou item cobrindo o instante no banco, renova o cache para agora
            if (channel.IdleBehavior == ChannelIdleBehavior.PreCache && maybePlayoutItem.IsRight)
            {
                foreach (PlayoutItemWithPath itemWithPath in maybePlayoutItem.RightToSeq())
                {
                    DateTimeOffset itemStartUtc = new DateTimeOffset(DateTime.SpecifyKind(itemWithPath.PlayoutItem.Start, DateTimeKind.Utc));
                    DateTimeOffset itemFinishUtc = new DateTimeOffset(DateTime.SpecifyKind(itemWithPath.PlayoutItem.Finish, DateTimeKind.Utc));
                    TimeSpan currentSeek = (now.ToUniversalTime() - itemStartUtc) + itemWithPath.PlayoutItem.InPoint;
                    if (currentSeek < TimeSpan.Zero) currentSeek = TimeSpan.Zero;

                    var renewedSession = new PreCachedChannelSession(
                        channel.Number,
                        channel.Id,
                        itemWithPath.PlayoutItem.PlayoutId,
                        itemWithPath.PlayoutItem,
                        null,
                        itemWithPath.Path,
                        currentSeek,
                        now.ToUniversalTime(),
                        itemStartUtc,
                        itemFinishUtc,
                        itemFinishUtc);

                    _channelPreCacheService.CacheSession(renewedSession);
                }
            }
        }

SkipDbPlayoutItemQuery:

        if (maybePlayoutItem.LeftAsEnumerable().Any(e => e is UnableToLocatePlayoutItem))
        {
            maybePlayoutItem = await _externalJsonPlayoutItemProvider.CheckForExternalJson(
                channel,
                now,
                ffprobePath,
                cancellationToken);
        }

        if (maybePlayoutItem.LeftAsEnumerable().Any(e => e is UnableToLocatePlayoutItem))
        {
            maybePlayoutItem = await _dynamicPlayoutItemService.CheckForFallback(
                dbContext,
                channel,
                now,
                cancellationToken);
        }

ResolveFallbackSlateDirect:
        // HMCast 3.0: Se não encontrou playout item nem fallback tradicional (ou force fallback), aciona o Fallback Slate do Canal
        if (maybePlayoutItem.LeftAsEnumerable().Any(e => e is UnableToLocatePlayoutItem or PlayoutItemDoesNotExistOnDisk))
        {
            Option<PlayoutItem> fallbackItem = await _channelFallbackSlateService.CreateFallbackPlayoutItem(
                channel,
                now,
                TimeSpan.FromMinutes(5),
                cancellationToken);

            foreach (PlayoutItem fbItem in fallbackItem)
            {
                _logger.LogInformation("Using Fallback Slate for channel {ChannelNumber}", channel.Number);
                maybePlayoutItem = await _dynamicPlayoutItemService.ValidatePlayoutItemPath(dbContext, fbItem, cancellationToken);
            }
        }

        foreach (PlayoutItemWithPath playoutItemWithPath in maybePlayoutItem.RightToSeq())
        {
            try
            {
                PlayoutItemViewModel viewModel = Mapper.ProjectToViewModel(playoutItemWithPath.PlayoutItem);
                if (!string.IsNullOrWhiteSpace(viewModel.Title))
                {
                    _logger.LogInformation(
                        "Channel {ChannelNumber} resolved playout item {Title} with path {Path}",
                        channel.Number,
                        viewModel.Title,
                        playoutItemWithPath.Path);
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Failed to get playout item title");
            }

            DateTimeOffset start = playoutItemWithPath.PlayoutItem.StartOffset;
            DateTimeOffset finish = playoutItemWithPath.PlayoutItem.FinishOffset;
            TimeSpan inPoint = playoutItemWithPath.PlayoutItem.InPoint;
            TimeSpan outPoint = playoutItemWithPath.PlayoutItem.OutPoint;
            DateTimeOffset effectiveNow = request.StartAtZero ? start : now;
            TimeSpan duration = finish - effectiveNow;
            TimeSpan originalDuration = duration;

            bool isComplete = true;

            Playout currentPlayout = channelPlayouts?.FirstOrDefault(p => p.Id == playoutItemWithPath.PlayoutItem.PlayoutId)
                ?? activePlayout.IfNoneUnsafe((Playout)null);

            if (currentPlayout == null && channelPlayouts == null)
            {
                int targetId = channel.MirrorSourceChannelId ?? channel.Id;
                channelPlayouts = await dbContext.Playouts
                    .AsNoTracking()
                    .Include(p => p.CalendarRules)
                    .Where(p => p.ChannelId == targetId)
                    .ToListAsync(cancellationToken);
                currentPlayout = channelPlayouts.FirstOrDefault(p => p.Id == playoutItemWithPath.PlayoutItem.PlayoutId);
            }

            // HMCast 3.0 (T11.8 / D15): Fim da janela: CortarNoHorario vs TerminarItemAtual
            if (currentPlayout != null && currentPlayout.WindowEndBehavior == PlayoutWindowEndBehavior.CortarNoHorario)
            {
                DateTimeOffset rangeStart = effectiveNow.AddDays(-1);
                DateTimeOffset rangeEnd = effectiveNow.AddDays(2);
                IReadOnlyList<PlayoutWindow> effectiveWindows = _playoutCalendarEvaluator.GetEffectiveWindows(
                    currentPlayout,
                    channelPlayouts ?? new List<Playout> { currentPlayout },
                    rangeStart,
                    rangeEnd);

                Option<PlayoutWindow> maybeCurrentWindow = effectiveWindows.Find(w => w.Contains(effectiveNow) || w.Contains(now));
                if (maybeCurrentWindow.IsNone && effectiveWindows.Count > 0)
                {
                    maybeCurrentWindow = effectiveWindows.Find(w => w.Start <= effectiveNow && w.End > effectiveNow);
                }

                foreach (PlayoutWindow currentWindow in maybeCurrentWindow)
                {
                    DateTimeOffset windowEnd = currentWindow.End;
                    if (finish > windowEnd)
                    {
                        _logger.LogInformation(
                            "Playout {PlayoutId} WindowEndBehavior is CortarNoHorario. Limiting item finish from {OriginalFinish} to window end {WindowEnd}",
                            currentPlayout.Id,
                            finish,
                            windowEnd);

                        finish = windowEnd;
                        outPoint = inPoint + (windowEnd - start);
                        if (outPoint < inPoint)
                        {
                            outPoint = inPoint;
                        }

                        duration = finish - effectiveNow;
                        if (duration < TimeSpan.Zero)
                        {
                            duration = TimeSpan.Zero;
                        }

                        isComplete = false;
                    }
                }
            }

            bool effectiveRealtime = request.HlsRealtime;

            // only work ahead on fallback filler up to 3 minutes in duration
            // since we always transcode a full fallback filler item
            if (!effectiveRealtime &&
                playoutItemWithPath.PlayoutItem.FillerKind is FillerKind.Fallback &&
                duration > TimeSpan.FromMinutes(3))
            {
                effectiveRealtime = true;
            }

            TimeSpan limit = TimeSpan.Zero;

            if (!effectiveRealtime)
            {
                // if we are working ahead, limit to 44s (multiple of segment size)
                limit = TimeSpan.FromSeconds(44);
            }

            if (request.IsTroubleshooting)
            {
                // if we are troubleshooting, limit to 30s
                limit = TimeSpan.FromSeconds(30);
            }

            if (limit > TimeSpan.Zero && duration > limit)
            {
                finish = effectiveNow + limit;
                outPoint = inPoint + limit;
                duration = limit;
                isComplete = false;
            }

            if (request.IsTroubleshooting)
            {
                channel.Number = FileSystemLayout.TranscodeTroubleshootingChannel;
            }

            if (_isDebugNoSync)
            {
                Command doesNotExistProcess = await _ffmpegProcessService.ForError(
                    ffmpegPath,
                    channel,
                    now,
                    duration,
                    $"DEBUG_NO_SYNC:\n{Mapper.GetDisplayTitle(playoutItemWithPath.PlayoutItem.MediaItem, Option<string>.None)}\nFrom: {start} To: {finish}",
                    effectiveRealtime,
                    request.PtsOffset,
                    channel.FFmpegProfile.VaapiDisplay,
                    channel.FFmpegProfile.VaapiDriver,
                    channel.FFmpegProfile.VaapiDevice,
                    Optional(channel.FFmpegProfile.QsvExtraHardwareFrames),
                    cancellationToken);

                return new PlayoutItemProcessModel(
                    doesNotExistProcess,
                    Option<GraphicsEngineContext>.None,
                    duration,
                    finish,
                    true,
                    effectiveNow.ToUnixTimeSeconds(),
                    Option<int>.None,
                    Optional(channel.PlayoutOffset),
                    !effectiveRealtime);
            }

            MediaVersion version = playoutItemWithPath.PlayoutItem.MediaItem.GetHeadVersion();

            string videoPath = playoutItemWithPath.Path;
            MediaVersion videoVersion = version;

            string audioPath = playoutItemWithPath.Path;
            MediaVersion audioVersion = version;

            if (channel.Mode != ChannelMode.Radio && playoutItemWithPath.PlayoutItem.MediaItem is Song song)
            {
                (videoPath, videoVersion) = await _songVideoGenerator.GenerateSongVideo(
                    song,
                    channel,
                    ffmpegPath,
                    ffprobePath,
                    playoutItemWithPath.PlayoutItem.Id,
                    cancellationToken);
            }

            if (playoutItemWithPath.PlayoutItem.MediaItem is Image)
            {
                audioPath = string.Empty;
                videoVersion.Streams ??= new List<ErsatzTV.Core.Domain.MediaStream>();
                if (videoVersion.Streams.Count == 0 || videoVersion.Streams.All(s => s.MediaStreamKind != MediaStreamKind.Video))
                {
                    videoVersion.Streams.Add(new ErsatzTV.Core.Domain.MediaStream
                    {
                        MediaStreamKind = MediaStreamKind.Video,
                        Index = 0,
                        Codec = "mjpeg"
                    });
                }
            }

            bool saveReports = await dbContext.ConfigElements
                .GetValue<bool>(ConfigElementKey.FFmpegSaveReports, cancellationToken)
                .Map(result => result.IfNone(false)) || request.IsTroubleshooting;

            _logger.LogDebug(
                "S: {Start}, F: {Finish}, In: {InPoint}, Out: {OutPoint}, EffNow: {EffectiveNow}, Dur: {Duration}",
                start,
                finish,
                inPoint,
                outPoint,
                effectiveNow,
                duration);

            PlayoutItem currentPlayoutItem = playoutItemWithPath.PlayoutItem;

            // HMCast 3.0: Garante carregamento dos MediaSkips se não vierem na query inicial
            if (currentPlayoutItem.MediaItem != null && currentPlayoutItem.MediaItem.MediaSkips == null)
            {
                currentPlayoutItem.MediaItem.MediaSkips = await dbContext.MediaSkips
                    .Where(ms => ms.MediaItemId == currentPlayoutItem.MediaItemId)
                    .ToListAsync(cancellationToken);
            }

            // HMCast 3.0: só busca contexto de itens adjacentes se o item atual tiver MediaSkips configurados.
            // Evita 2 queries desnecessárias ao banco para itens sem cortes definidos.
            var mediaSkips = new List<System.Tuple<TimeSpan, TimeSpan>>();
            if (currentPlayoutItem.MediaItem?.MediaSkips is { Count: > 0 })
            {
                PlayoutItem previousPlayoutItem = await dbContext.PlayoutItems
                    .Include(i => i.MediaItem)
                    .ThenInclude(mi => (mi as Episode).Season)
                    .ThenInclude(s => s.Show)
                    .Where(i => i.PlayoutId == currentPlayoutItem.PlayoutId && i.StartOffset < currentPlayoutItem.StartOffset)
                    .OrderByDescending(i => i.StartOffset)
                    .FirstOrDefaultAsync(cancellationToken);

                PlayoutItem nextPlayoutItem = await dbContext.PlayoutItems
                    .Include(i => i.MediaItem)
                    .ThenInclude(mi => (mi as Episode).Season)
                    .ThenInclude(s => s.Show)
                    .Where(i => i.PlayoutId == currentPlayoutItem.PlayoutId && i.StartOffset > currentPlayoutItem.StartOffset)
                    .OrderBy(i => i.StartOffset)
                    .FirstOrDefaultAsync(cancellationToken);

                // Detecta corretamente se é o primeiro/último item do playout (sessão)
                bool isFirstItemInSession = previousPlayoutItem == null;
                bool isLastItemInSession = nextPlayoutItem == null;

                List<MediaSkip> activeSkips = ErsatzTV.Core.Scheduling.MediaSkipEvaluator.GetActiveSkips(
                    currentPlayoutItem.MediaItem,
                    previousPlayoutItem?.MediaItem,
                    nextPlayoutItem?.MediaItem,
                    isFirstItemInSession,
                    isLastItemInSession);

                mediaSkips = activeSkips.Select(s => new System.Tuple<TimeSpan, TimeSpan>(s.Start, s.End)).ToList();
            }


            PlayoutItemResult playoutItemResult = await _ffmpegProcessService.ForPlayoutItem(
                ffmpegPath,
                ffprobePath,
                saveReports,
                channel,
                new MediaItemVideoVersion(playoutItemWithPath.PlayoutItem.MediaItem, videoVersion),
                new MediaItemAudioVersion(playoutItemWithPath.PlayoutItem.MediaItem, audioVersion),
                videoPath,
                audioPath,
                settings => GetSubtitles(playoutItemWithPath, channel, settings),
                playoutItemWithPath.PlayoutItem.PreferredAudioLanguageCode ?? channel.PreferredAudioLanguageCode,
                playoutItemWithPath.PlayoutItem.PreferredAudioTitle ?? channel.PreferredAudioTitle,
                playoutItemWithPath.PlayoutItem.PreferredSubtitleLanguageCode ?? channel.PreferredSubtitleLanguageCode,
                playoutItemWithPath.PlayoutItem.SubtitleMode ?? channel.SubtitleMode,
                start,
                finish,
                effectiveNow,
                originalDuration,
                [],
                channel.FFmpegProfile.VaapiDisplay,
                channel.FFmpegProfile.VaapiDriver,
                channel.FFmpegProfile.VaapiDevice,
                Optional(channel.FFmpegProfile.QsvExtraHardwareFrames),
                effectiveRealtime,
                playoutItemWithPath.PlayoutItem.MediaItem is RemoteStream { IsLive: true }
                    ? StreamInputKind.Live
                    : StreamInputKind.Vod,
                playoutItemWithPath.PlayoutItem.FillerKind,
                inPoint,
                request.ChannelStartTime,
                mediaSkips: mediaSkips,
                request.PtsOffset,
                request.TargetFramerate,
                request.IsTroubleshooting ? FileSystemLayout.TranscodeTroubleshootingFolder : Option<string>.None,
                _ => { },
                canProxy: true,
                cancellationToken: cancellationToken);

            var result = new PlayoutItemProcessModel(
                playoutItemResult.Process,
                playoutItemResult.GraphicsEngineContext,
                duration,
                finish,
                isComplete,
                effectiveNow.ToUnixTimeSeconds(),
                playoutItemResult.MediaItemId,
                Optional(channel.PlayoutOffset),
                !effectiveRealtime);

            return Right<BaseError, PlayoutItemProcessModel>(result);
        }

        foreach (BaseError error in maybePlayoutItem.LeftToSeq())
        {
            Option<DateTimeOffset> maybeNextStart = await dbContext.PlayoutItems
                .Filter(pi => pi.Playout.ChannelId == (channel.MirrorSourceChannelId ?? channel.Id))
                .Filter(pi => pi.Start > now.UtcDateTime)
                .OrderBy(pi => pi.Start)
                .FirstOrDefaultAsync(cancellationToken)
                .Map(Optional)
                .MapT(pi => pi.StartOffset);

            Option<TimeSpan> maybeDuration = maybeNextStart.Map(s => s - now);

            // limit working ahead on errors to 1 minute
            if (!request.HlsRealtime &&
                await maybeDuration.IfNoneAsync(TimeSpan.FromMinutes(2)) > TimeSpan.FromMinutes(1))
            {
                maybeNextStart = now.AddMinutes(1);
                maybeDuration = TimeSpan.FromMinutes(1);
            }

            DateTimeOffset finish = maybeNextStart.Match(s => s, () => now);

            if (request.IsTroubleshooting)
            {
                channel.Number = FileSystemLayout.TranscodeTroubleshootingChannel;

                maybeDuration = TimeSpan.FromSeconds(30);
                finish = now + TimeSpan.FromSeconds(30);
            }

            _logger.LogWarning(
                "Error locating playout item {@Error}. Will display error from {Start} to {Finish}",
                error,
                now,
                finish);

            switch (error)
            {
                case UnableToLocatePlayoutItem:
                    Command offlineProcess = await _ffmpegProcessService.ForError(
                        ffmpegPath,
                        channel,
                        now,
                        maybeDuration,
                        "Channel is Offline",
                        request.HlsRealtime,
                        request.PtsOffset,
                        channel.FFmpegProfile.VaapiDisplay,
                        channel.FFmpegProfile.VaapiDriver,
                        channel.FFmpegProfile.VaapiDevice,
                        Optional(channel.FFmpegProfile.QsvExtraHardwareFrames),
                        cancellationToken);

                    return new PlayoutItemProcessModel(
                        offlineProcess,
                        Option<GraphicsEngineContext>.None,
                        maybeDuration,
                        finish,
                        true,
                        now.ToUnixTimeSeconds(),
                        Option<int>.None,
                        Optional(channel.PlayoutOffset),
                        !request.HlsRealtime);
                case PlayoutItemDoesNotExistOnDisk:
                    Command doesNotExistProcess = await _ffmpegProcessService.ForError(
                        ffmpegPath,
                        channel,
                        now,
                        maybeDuration,
                        error.Value,
                        request.HlsRealtime,
                        request.PtsOffset,
                        channel.FFmpegProfile.VaapiDisplay,
                        channel.FFmpegProfile.VaapiDriver,
                        channel.FFmpegProfile.VaapiDevice,
                        Optional(channel.FFmpegProfile.QsvExtraHardwareFrames),
                        cancellationToken);

                    return new PlayoutItemProcessModel(
                        doesNotExistProcess,
                        Option<GraphicsEngineContext>.None,
                        maybeDuration,
                        finish,
                        true,
                        now.ToUnixTimeSeconds(),
                        Option<int>.None,
                        Optional(channel.PlayoutOffset),
                        !request.HlsRealtime);
                default:
                    Command errorProcess = await _ffmpegProcessService.ForError(
                        ffmpegPath,
                        channel,
                        now,
                        maybeDuration,
                        "Channel is Offline",
                        request.HlsRealtime,
                        request.PtsOffset,
                        channel.FFmpegProfile.VaapiDisplay,
                        channel.FFmpegProfile.VaapiDriver,
                        channel.FFmpegProfile.VaapiDevice,
                        Optional(channel.FFmpegProfile.QsvExtraHardwareFrames),
                        cancellationToken);

                    return new PlayoutItemProcessModel(
                        errorProcess,
                        Option<GraphicsEngineContext>.None,
                        maybeDuration,
                        finish,
                        true,
                        now.ToUnixTimeSeconds(),
                        Option<int>.None,
                        Optional(channel.PlayoutOffset),
                        !request.HlsRealtime);
            }
        }

        return BaseError.New($"Unexpected error locating playout item for channel {channel.Number}");
    }

    private async Task<List<Subtitle>> GetSubtitles(
        PlayoutItemWithPath playoutItemWithPath,
        Channel channel,
        FFmpegPlaybackSettings settings)
    {
        List<Subtitle> allSubtitles = playoutItemWithPath.PlayoutItem.MediaItem switch
        {
            Episode episode => await Optional(episode.EpisodeMetadata).Flatten().HeadOrNone()
                .Map(mm => mm.Subtitles ?? [])
                .IfNoneAsync([]),
            Movie movie => await Optional(movie.MovieMetadata).Flatten().HeadOrNone()
                .Map(mm => mm.Subtitles ?? [])
                .IfNoneAsync([]),
            MusicVideo musicVideo => await GetMusicVideoSubtitles(musicVideo, channel, settings),
            OtherVideo otherVideo => await Optional(otherVideo.OtherVideoMetadata).Flatten().HeadOrNone()
                .Map(mm => mm.Subtitles ?? [])
                .IfNoneAsync([]),
            _ => []
        };

        bool isMediaServer = playoutItemWithPath.PlayoutItem.MediaItem is PlexMovie or PlexEpisode or PlexOtherVideo
            or JellyfinMovie or JellyfinEpisode or EmbyMovie or EmbyEpisode;

        if (isMediaServer)
        {
            // closed captions are currently unsupported
            allSubtitles.RemoveAll(s => s.Codec == "eia_608");
        }

        return allSubtitles;
    }

    private async Task<List<Subtitle>> GetMusicVideoSubtitles(
        MusicVideo musicVideo,
        Channel channel,
        FFmpegPlaybackSettings settings)
    {
        var subtitles = new List<Subtitle>();

        switch (channel.MusicVideoCreditsMode)
        {
            case ChannelMusicVideoCreditsMode.GenerateSubtitles:
                string templateName = channel.MusicVideoCreditsTemplate;
                if (!string.IsNullOrWhiteSpace(templateName))
                {
                    var fileWithExtension = $"{templateName}.sbntxt";
                    subtitles.AddRange(
                        await _musicVideoCreditsGenerator.GenerateCreditsSubtitleFromTemplate(
                            musicVideo,
                            channel.FFmpegProfile,
                            settings.StreamSeek,
                            Path.Combine(FileSystemLayout.MusicVideoCreditsTemplatesFolder, fileWithExtension)));
                }
                else
                {
                    _logger.LogWarning(
                        "Music video credits template name is missing; falling back to built-in template");

                    subtitles.AddRange(
                        await _musicVideoCreditsGenerator.GenerateCreditsSubtitle(musicVideo, channel.FFmpegProfile));
                }

                break;
            case ChannelMusicVideoCreditsMode.None:
            default:
                subtitles.AddRange(
                    await Optional(musicVideo.MusicVideoMetadata).Flatten().HeadOrNone()
                        .Map(mm => mm.Subtitles)
                        .IfNoneAsync([]));
                break;
        }

        return subtitles;
    }
}
