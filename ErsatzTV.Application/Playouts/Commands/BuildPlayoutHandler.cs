using System.Threading.Channels;
using EFCore.BulkExtensions;
using ErsatzTV.Application.Channels;
using ErsatzTV.Application.Streaming;
using ErsatzTV.Application.Subtitles;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Scheduling;
using ErsatzTV.Core.Interfaces.FFmpeg;
using ErsatzTV.Core.Interfaces.Locking;
using ErsatzTV.Core.Interfaces.Scheduling;
using ErsatzTV.Core.Interfaces.Streaming;
using ErsatzTV.Core.Notifications;
using ErsatzTV.Core.Scheduling;
using ErsatzTV.Infrastructure.Data;
using ErsatzTV.Infrastructure.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Channel = ErsatzTV.Core.Domain.Channel;
using ErsatzTV.Core.FFmpeg;

namespace ErsatzTV.Application.Playouts;

public class BuildPlayoutHandler : IRequestHandler<BuildPlayout, Either<BaseError, Unit>>
{
    private readonly IDbContextFactory<TvContext> _dbContextFactory;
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
        IDbContextFactory<TvContext> dbContextFactory,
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
        _dbContextFactory = dbContextFactory;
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

        await using (TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            var playoutInfo = await dbContext.Playouts
                .AsNoTracking()
                .Where(p => p.Id == request.PlayoutId)
                .Select(p => new { p.CompletedAt, ChannelNumber = p.Channel.Number, ChannelId = p.ChannelId })
                .FirstOrDefaultAsync(cancellationToken);

            if (playoutInfo != null)
            {
                channelNumber = playoutInfo.ChannelNumber;
                maybeMirrors = await dbContext.Channels
                    .AsNoTracking()
                    .Where(c => c.MirrorSourceChannelId == playoutInfo.ChannelId)
                    .Select(c => c.Number)
                    .ToListAsync(cancellationToken);
            }

            if (playoutInfo != null && playoutInfo.CompletedAt != null && request.Mode is not PlayoutBuildMode.Reset)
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

            {
                await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
                Validation<BaseError, Playout> validation = await Validate(dbContext, request, cancellationToken);
                result = await validation.Match(
                    playout => ApplyUpdateRequest(dbContext, request, playout, cancellationToken),
                    error => Task.FromResult<Either<BaseError, PlayoutBuildResult>>(error.Join()));
            }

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
                        new ErsatzTV.Infrastructure.Data.Repositories.ChannelRepository(_dbContextFactory),
                        new ErsatzTV.Infrastructure.Data.Repositories.PlayoutRepository(_dbContextFactory),
                        _ffmpegSegmenterService,
                        Microsoft.Extensions.Logging.Abstractions.NullLogger<ChannelStreamingReevaluator>.Instance)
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
        TvContext dbContext,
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

        await dbContext.PlayoutBuildStatus
            .Where(pbs => pbs.PlayoutId == playout.Id)
            .ExecuteDeleteAsync(cancellationToken);

        var newBuildStatus = new PlayoutBuildStatus
        {
            PlayoutId = playout.Id,
            LastBuild = DateTimeOffset.Now
        };

        try
        {
            PlayoutReferenceData referenceData = await GetReferenceData(
                dbContext,
                playout.Id,
                playout.ScheduleKind);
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
                    var changeCount = 0;

                    if (result.ClearItems)
                    {
                        changeCount += await dbContext.PlayoutItems
                            .Where(pi => pi.PlayoutId == playout.Id)
                            .ExecuteDeleteAsync(cancellationToken);
                    }

                    foreach (DateTimeOffset removeBefore in result.RemoveBefore)
                    {
                        changeCount += await dbContext.PlayoutItems
                            .Where(pi => pi.PlayoutId == playout.Id)
                            .Where(pi => pi.Finish < removeBefore.UtcDateTime - referenceData.MaxPlayoutOffset)
                            .ExecuteDeleteAsync(cancellationToken);
                    }

                    foreach (DateTimeOffset removeAfter in result.RemoveAfter)
                    {
                        changeCount += await dbContext.PlayoutItems
                            .Where(pi => pi.PlayoutId == playout.Id)
                            .Where(pi => pi.Start >= removeAfter.UtcDateTime)
                            .ExecuteDeleteAsync(cancellationToken);
                    }

                    if (result.ItemsToRemove.Count > 0)
                    {
                        changeCount += await dbContext.PlayoutItems
                            .Where(pi => result.ItemsToRemove.Contains(pi.Id))
                            .ExecuteDeleteAsync(cancellationToken);
                    }

                    if (result.AddedItems.Count > 0)
                    {
                        changeCount += 1;
                        await dbContext.BulkInsertAsync(result.AddedItems, cancellationToken: cancellationToken);
                    }

                    if (result.HistoryToRemove.Count > 0)
                    {
                        changeCount += await dbContext.PlayoutHistory
                            .Where(ph => result.HistoryToRemove.Contains(ph.Id))
                            .ExecuteDeleteAsync(cancellationToken);
                    }

                    if (result.AddedHistory.Count > 0)
                    {
                        changeCount += 1;
                        await dbContext.BulkInsertAsync(result.AddedHistory, cancellationToken: cancellationToken);
                    }

                    dbContext.Entry(playout).Property(p => p.CompletedAt).IsModified = true;
                    dbContext.Entry(playout).Property(p => p.OnDemandCheckpoint).IsModified = true;

                    // let any active segmenter processes know that the playout has been modified
                    // and therefore the segmenter may need to seek into the next item instead of
                    // starting at the beginning (if already working ahead)
                    changeCount += await dbContext.SaveChangesAsync(cancellationToken);
                    bool hasChanges = changeCount > 0 || referenceData.Channel.PlayoutMode is ChannelPlayoutMode.OnDemand;

                    List<string> maybeMirrors = await dbContext.Channels
                        .AsNoTracking()
                        .Filter(c => c.MirrorSourceChannelId == referenceData.Channel.Id)
                        .Map(c => c.Number)
                        .ToListAsync(cancellationToken);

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
                await dbContext.PlayoutBuildStatus.AddAsync(newBuildStatus, CancellationToken.None);
                await dbContext.SaveChangesAsync(CancellationToken.None);
            }
            catch (Exception)
            {
                // do nothing
            }
        }
    }

    private static Task<Validation<BaseError, Playout>> Validate(
        TvContext dbContext,
        BuildPlayout request,
        CancellationToken cancellationToken) =>
        PlayoutMustExist(dbContext, request, cancellationToken);

    private static async Task<Validation<BaseError, Playout>> PlayoutMustExist(
        TvContext dbContext,
        BuildPlayout buildPlayout,
        CancellationToken cancellationToken)
    {
        Option<Playout> maybePlayout = await dbContext.Playouts
            .Include(p => p.Anchor)
            .Include(p => p.CalendarRules)
            .SelectOneAsync(p => p.Id, p => p.Id == buildPlayout.PlayoutId, cancellationToken);

        foreach (Playout playout in maybePlayout)
        {
            switch (playout.ScheduleKind)
            {
                case PlayoutScheduleKind.Classic:
                    await dbContext.Entry(playout)
                        .Collection(p => p.FillGroupIndices)
                        .LoadAsync(cancellationToken);

                    foreach (PlayoutScheduleItemFillGroupIndex fillGroupIndex in playout.FillGroupIndices)
                    {
                        await dbContext.Entry(fillGroupIndex)
                            .Reference(fgi => fgi.EnumeratorState)
                            .LoadAsync(cancellationToken);
                    }

                    await dbContext.Entry(playout)
                        .Collection(p => p.ProgramScheduleAnchors)
                        .LoadAsync(cancellationToken);

                    foreach (PlayoutProgramScheduleAnchor anchor in playout.ProgramScheduleAnchors)
                    {
                        await dbContext.Entry(anchor)
                            .Reference(a => a.EnumeratorState)
                            .LoadAsync(cancellationToken);
                    }

                    break;
            }
        }

        return maybePlayout.ToValidation<BaseError>("Playout does not exist.");
    }

    private static async Task<PlayoutReferenceData> GetReferenceData(
        TvContext dbContext,
        int playoutId,
        PlayoutScheduleKind scheduleKind)
    {
        Channel channel = await dbContext.Channels
            .AsNoTracking()
            .Where(c => c.Playouts.Any(p => p.Id == playoutId))
            .FirstOrDefaultAsync();

        TimeSpan maxPlayoutOffset = TimeSpan.Zero;
        List<Channel> mirrorChannels = await dbContext.Channels
            .AsNoTracking()
            .Where(c => c.MirrorSourceChannelId == channel.Id)
            .ToListAsync();
        foreach (var mirrorChannel in mirrorChannels)
        {
            var offset = mirrorChannel.PlayoutOffset ?? TimeSpan.Zero;
            if (offset > maxPlayoutOffset)
            {
                maxPlayoutOffset = offset;
            }
        }

        List<PlayoutItem> existingItems = await dbContext.PlayoutItems
            .AsNoTracking()
            .Where(pi => pi.PlayoutId == playoutId)
            .OrderBy(pi => pi.Finish)
            .ToListAsync();

        ProgramSchedule programSchedule = await dbContext.ProgramSchedules
            .AsNoTracking()
            .Where(ps => ps.Playouts.Any(p => p.Id == playoutId))
            .Include(ps => ps.Items)
            .ThenInclude(psi => psi.Collection)
            .Include(ps => ps.Items)
            .ThenInclude(psi => psi.MediaItem)
            .Include(ps => ps.Items)
            .ThenInclude(psi => psi.Commercials)
            .ThenInclude(c => c.CommercialPreset)
            .ThenInclude(cp => cp.Collection)
            .Include(ps => ps.Items)
            .ThenInclude(psi => psi.Commercials)
            .ThenInclude(c => c.CommercialPreset)
            .ThenInclude(cp => cp.MediaItem)
            .FirstOrDefaultAsync();

        List<ProgramScheduleAlternate> programScheduleAlternates = await dbContext.ProgramScheduleAlternates
            .AsNoTracking()
            .Where(pt => pt.PlayoutId == playoutId)
            .Include(a => a.ProgramSchedule)
            .ThenInclude(ps => ps.Items)
            .ThenInclude(psi => psi.Collection)
            .Include(a => a.ProgramSchedule)
            .ThenInclude(ps => ps.Items)
            .ThenInclude(psi => psi.MediaItem)
            .Include(a => a.ProgramSchedule)
            .ThenInclude(ps => ps.Items)
            .ThenInclude(psi => psi.Commercials)
            .ThenInclude(c => c.CommercialPreset)
            .ThenInclude(cp => cp.Collection)
            .Include(a => a.ProgramSchedule)
            .ThenInclude(ps => ps.Items)
            .ThenInclude(psi => psi.Commercials)
            .ThenInclude(c => c.CommercialPreset)
            .ThenInclude(cp => cp.MediaItem)
            .ToListAsync();

        List<PlayoutHistory> playoutHistory = await dbContext.PlayoutHistory
            .AsNoTracking()
            .Where(h => h.PlayoutId == playoutId)
            .ToListAsync();

        List<Playout> channelPlayouts = await dbContext.Playouts
            .AsNoTracking()
            .Where(p => p.ChannelId == channel.Id)
            .Include(p => p.CalendarRules)
            .Include(p => p.ProgramSchedule)
            .ToListAsync();

        return new PlayoutReferenceData(
            channel,
            existingItems,
            programSchedule,
            programScheduleAlternates,
            playoutHistory,
            maxPlayoutOffset,
            channelPlayouts);
    }
}
