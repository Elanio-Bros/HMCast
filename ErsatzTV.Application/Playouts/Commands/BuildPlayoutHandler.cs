using System.Threading.Channels;
using ErsatzTV.Application.Channels;
using ErsatzTV.Application.Streaming;
using ErsatzTV.Application.Subtitles;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Scheduling;
using ErsatzTV.Core.Interfaces.FFmpeg;
using ErsatzTV.Core.Interfaces.Locking;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Scheduling;
using ErsatzTV.Core.Interfaces.Streaming;
using ErsatzTV.Core.Notifications;
using ErsatzTV.Core.Scheduling;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ErsatzTV.Core.FFmpeg;

namespace ErsatzTV.Application.Playouts;

public class BuildPlayoutHandler : IRequestHandler<BuildPlayout, Either<BaseError, Unit>>
{
    private readonly IPlayoutRepository _playoutRepository;
    private readonly IChannelRepository _channelRepository;
    private readonly IEntityLocker _entityLocker;
    private readonly IExternalJsonPlayoutBuilder _externalJsonPlayoutBuilder;
    private readonly IFFmpegSegmenterService _ffmpegSegmenterService;
    private readonly IPlayoutGapInserter _playoutGapInserter;
    private readonly IPlayoutTimeShifter _playoutTimeShifter;
    private readonly ChannelWriter<IBackgroundServiceRequest> _workerChannel;
    private readonly ILogger<BuildPlayoutHandler> _logger;
    private readonly IScriptedPlayoutBuilder _scriptedPlayoutBuilder;
    private readonly IUniversalPlayoutRouter _universalPlayoutRouter;
    private readonly IChannelStreamingReevaluator _channelStreamingReevaluator;
    private readonly IMediator _mediator;

    public BuildPlayoutHandler(
        IPlayoutRepository playoutRepository,
        IChannelRepository channelRepository,
        IScriptedPlayoutBuilder scriptedPlayoutBuilder,
        IExternalJsonPlayoutBuilder externalJsonPlayoutBuilder,
        IUniversalPlayoutRouter universalPlayoutRouter,
        IFFmpegSegmenterService ffmpegSegmenterService,
        IEntityLocker entityLocker,
        IPlayoutTimeShifter playoutTimeShifter,
        IPlayoutGapInserter playoutGapInserter,
        ChannelWriter<IBackgroundServiceRequest> workerChannel,
        ILogger<BuildPlayoutHandler> logger,
        IChannelStreamingReevaluator channelStreamingReevaluator = null,
        IMediator mediator = null)
    {
        _playoutRepository = playoutRepository;
        _channelRepository = channelRepository;
        _scriptedPlayoutBuilder = scriptedPlayoutBuilder;
        _externalJsonPlayoutBuilder = externalJsonPlayoutBuilder;
        _universalPlayoutRouter = universalPlayoutRouter;
        _ffmpegSegmenterService = ffmpegSegmenterService;
        _entityLocker = entityLocker;
        _playoutTimeShifter = playoutTimeShifter;
        _playoutGapInserter = playoutGapInserter;
        _workerChannel = workerChannel;
        _logger = logger;
        _channelStreamingReevaluator = channelStreamingReevaluator;
        _mediator = mediator;
    }

    public async Task<Either<BaseError, Unit>> Handle(BuildPlayout request, CancellationToken cancellationToken)
    {
        string channelNumber = null;
        List<string> maybeMirrors = [];

        Option<PlayoutBuildInfo> maybePlayoutInfo =
            await _playoutRepository.GetBuildInfo(request.PlayoutId, cancellationToken);

        foreach (PlayoutBuildInfo playoutInfo in maybePlayoutInfo)
        {
            channelNumber = playoutInfo.ChannelNumber;
            maybeMirrors = await _channelRepository.GetMirrorChannelNumbers(playoutInfo.ChannelId, cancellationToken);

            if (playoutInfo.CompletedAt != null && request.Mode is not PlayoutBuildMode.Reset)
            {
                _logger.LogInformation(
                    "Playout {PlayoutId} is completed at {CompletedAt}; skipping build for mode {Mode}",
                    request.PlayoutId,
                    playoutInfo.CompletedAt,
                    request.Mode);
                return Unit.Default;
            }
        }

        await _entityLocker.LockPlayout(request.PlayoutId);
        Either<BaseError, PlayoutBuildResult> result;

        try
        {
            if (request.Mode is not PlayoutBuildMode.Reset)
            {
                // this needs to happen before we load the playout in this handler because it modifies items, etc
                await _playoutTimeShifter.TimeShift(request.PlayoutId, DateTimeOffset.Now, false, cancellationToken);
            }

            Validation<BaseError, Playout> validation = await Validate(request, cancellationToken);
            result = await validation.Match(
                playout => ApplyUpdateRequest(request, playout, cancellationToken),
                error => Task.FromResult<Either<BaseError, PlayoutBuildResult>>(error.Join()));

            // after dbcontext is closed
            foreach (PlayoutBuildResult playoutBuildResult in result.RightToSeq())
            {
                foreach (DateTimeOffset timeShiftTo in playoutBuildResult.TimeShiftTo)
                {
                    await _playoutTimeShifter.TimeShift(request.PlayoutId, timeShiftTo, false, cancellationToken);
                }

                // must happen after any time shift, and before the playout is unlocked so that
                // the ui sees items and gaps from the same build
                await _playoutGapInserter.InsertGaps(request.PlayoutId, cancellationToken);

                if (playoutBuildResult.Warnings.DurationFillerSkipped > 0)
                {
                    _logger.LogDebug(
                        "Playout {PlayoutId} skipped {Count} filler items to try to fit in a small remaining duration",
                        request.PlayoutId,
                        playoutBuildResult.Warnings.DurationFillerSkipped);
                }
            }
        }
        finally
        {
            await _entityLocker.UnlockPlayout(request.PlayoutId);
        }

        // Lock liberado com sucesso. Agora executa reavaliação condicional e notificação de UI
        if (result.IsRight && !string.IsNullOrWhiteSpace(channelNumber))
        {
            IChannelStreamingReevaluator reevaluator = _channelStreamingReevaluator ??
                (_ffmpegSegmenterService != null
                    ? new ChannelStreamingReevaluator(
                        _channelRepository,
                        _playoutRepository,
                        _ffmpegSegmenterService,
                        NullLogger<ChannelStreamingReevaluator>.Instance)
                    : null);

            if (reevaluator != null)
            {
                await reevaluator.ReevaluateChannelIfNeeded(channelNumber, cancellationToken);
                foreach (string mirror in maybeMirrors)
                {
                    await reevaluator.ReevaluateChannelIfNeeded(mirror, cancellationToken);
                }
            }

            if (_mediator != null)
            {
                await _mediator.Publish(new PlayoutUpdatedNotification(request.PlayoutId, false), cancellationToken);
            }
        }

        return result.Map(_ => Unit.Default);
    }

    private async Task<Either<BaseError, PlayoutBuildResult>> ApplyUpdateRequest(
        BuildPlayout request,
        Playout playout,
        CancellationToken cancellationToken)
    {
        var channelName = "[unknown]";

        if (request.Mode is PlayoutBuildMode.Reset)
        {
            playout.CompletedAt = null;
            playout.OnDemandCheckpoint = null;
            playout.Anchor = null;
        }

        await _playoutRepository.ClearBuildStatus(playout.Id, cancellationToken);

        var newBuildStatus = new PlayoutBuildStatus
        {
            PlayoutId = playout.Id,
            LastBuild = DateTimeOffset.Now
        };

        try
        {
            PlayoutReferenceData referenceData = await _playoutRepository.GetReferenceData(
                playout.Id,
                cancellationToken);
            string channelNumber = referenceData.Channel.Number;
            channelName = referenceData.Channel.Name;
            Either<BaseError, PlayoutBuildResult> buildResult = BaseError.New("Unsupported schedule kind");

            switch (playout.ScheduleKind)
            {
                case PlayoutScheduleKind.Scripted:
                    buildResult = await _scriptedPlayoutBuilder.Build(
                        request.Start,
                        playout,
                        referenceData,
                        request.Mode,
                        cancellationToken);
                    break;
                case PlayoutScheduleKind.ExternalJson:
                    await _externalJsonPlayoutBuilder.Build(playout, request.Mode, cancellationToken);
                    break;
                default:
                    buildResult = await _universalPlayoutRouter.RouteAndBuild(
                        request.Start,
                        playout,
                        referenceData,
                        request.Mode,
                        cancellationToken);
                    break;
            }

            return await buildResult.MatchAsync<Either<BaseError, PlayoutBuildResult>>(
                async result =>
                {
                    // let any active segmenter processes know that the playout has been modified
                    // and therefore the segmenter may need to seek into the next item instead of
                    // starting at the beginning (if already working ahead)
                    int changeCount = await _playoutRepository.ApplyBuildResult(
                        playout,
                        result,
                        referenceData.MaxPlayoutOffset,
                        cancellationToken);
                    bool hasChanges = changeCount > 0 || referenceData.Channel.PlayoutMode is ChannelPlayoutMode.OnDemand;

                    List<string> maybeMirrors =
                        await _channelRepository.GetMirrorChannelNumbers(referenceData.Channel.Id, cancellationToken);

                    if (request.Mode is PlayoutBuildMode.Reset || (request.Mode != PlayoutBuildMode.Continue && hasChanges))
                    {
                        _ffmpegSegmenterService?.PlayoutUpdated(referenceData.Channel.Number);

                        foreach (string mirrorChannelNumber in maybeMirrors)
                        {
                            _ffmpegSegmenterService?.PlayoutUpdated(mirrorChannelNumber);
                        }
                    }

                    await _workerChannel.WriteAsync(
                        new CheckForOverlappingPlayoutItems(request.PlayoutId),
                        cancellationToken);

                    string fileName = Path.Combine(FileSystemLayout.ChannelGuideCacheFolder, $"{channelNumber}.xml");
                    if (hasChanges || !File.Exists(fileName) ||
                        playout.ScheduleKind is PlayoutScheduleKind.ExternalJson)
                    {
                        await _workerChannel.WriteAsync(new RefreshChannelData(channelNumber), cancellationToken);

                        // refresh guide data for all mirror channels, too
                        foreach (string mirror in maybeMirrors)
                        {
                            await _workerChannel.WriteAsync(new RefreshChannelData(mirror), cancellationToken);
                        }
                    }

                    await _workerChannel.WriteAsync(new SyncNextPlayout(channelNumber), cancellationToken);
                    foreach (string mirror in maybeMirrors)
                    {
                        await _workerChannel.WriteAsync(new SyncNextPlayout(mirror), cancellationToken);
                    }

                    await _workerChannel.WriteAsync(new ExtractEmbeddedSubtitles(playout.Id), cancellationToken);

                    newBuildStatus.Success = true;

                    return result;
                },
                error =>
                {
                    newBuildStatus.Success = false;
                    newBuildStatus.Message = error.Value;

                    return Task.FromResult<Either<BaseError, PlayoutBuildResult>>(error);
                });
        }
        catch (Exception ex) when (ex is TaskCanceledException or OperationCanceledException)
        {
            newBuildStatus.Success = false;
            newBuildStatus.Message = $"Timeout building playout for channel {channelName}";

            return BaseError.New(
                $"Timeout building playout for channel {channelName}; this may be a bug!");
        }
        catch (Exception ex)
        {
            DebugBreak.Break();

            newBuildStatus.Success = false;
            newBuildStatus.Message = $"Unexpected error building playout for channel {channelName}: {ex}";

            return BaseError.New(
                $"Unexpected error building playout for channel {channelName}: {ex.Message}");
        }
        finally
        {
            try
            {
                await _playoutRepository.AddBuildStatus(newBuildStatus, CancellationToken.None);
            }
            catch (Exception)
            {
                // do nothing
            }
        }
    }

    private Task<Validation<BaseError, Playout>> Validate(
        BuildPlayout request,
        CancellationToken cancellationToken) =>
        PlayoutMustExist(request, cancellationToken);

    private async Task<Validation<BaseError, Playout>> PlayoutMustExist(
        BuildPlayout buildPlayout,
        CancellationToken cancellationToken)
    {
        Option<Playout> maybePlayout =
            await _playoutRepository.GetPlayoutForBuild(buildPlayout.PlayoutId, cancellationToken);

        return maybePlayout.ToValidation<BaseError>("Playout does not exist.");
    }
}
