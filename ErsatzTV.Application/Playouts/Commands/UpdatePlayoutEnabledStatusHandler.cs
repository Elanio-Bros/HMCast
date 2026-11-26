using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using ErsatzTV.Application.Channels;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.FFmpeg;
using ErsatzTV.Core.Notifications;
using ErsatzTV.Core.Scheduling;
using ErsatzTV.Infrastructure.Data;
using LanguageExt;
using MediatR;
using Microsoft.EntityFrameworkCore;
using ErsatzTV.Core.FFmpeg;
using ErsatzTV.Core.Interfaces.Streaming;
using ErsatzTV.Application.Streaming;

namespace ErsatzTV.Application.Playouts;

public class UpdatePlayoutEnabledStatusHandler :
    IRequestHandler<UpdatePlayoutEnabledStatus, Either<BaseError, Unit>>,
    IRequestHandler<TogglePlayoutEnabled, Either<BaseError, Unit>>
{
    private readonly IDbContextFactory<TvContext> _dbContextFactory;
    private readonly ChannelWriter<IBackgroundServiceRequest> _workerChannel;
    private readonly IFFmpegSegmenterService _ffmpegSegmenterService;
    private readonly IChannelStreamingReevaluator _channelStreamingReevaluator;
    private readonly IMediator _mediator;

    public UpdatePlayoutEnabledStatusHandler(
        IDbContextFactory<TvContext> dbContextFactory,
        ChannelWriter<IBackgroundServiceRequest> workerChannel,
        IFFmpegSegmenterService ffmpegSegmenterService = null,
        IMediator mediator = null,
        IChannelStreamingReevaluator channelStreamingReevaluator = null)
    {
        _dbContextFactory = dbContextFactory;
        _workerChannel = workerChannel;
        _ffmpegSegmenterService = ffmpegSegmenterService;
        _mediator = mediator;
        _channelStreamingReevaluator = channelStreamingReevaluator;
    }

    public async Task<Either<BaseError, Unit>> Handle(
        UpdatePlayoutEnabledStatus request,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        Playout playout = await dbContext.Playouts
            .Include(p => p.CalendarRules)
            .Include(p => p.ProgramSchedule)
            .Include(p => p.Channel)
            .FirstOrDefaultAsync(p => p.Id == request.PlayoutId, cancellationToken);

        if (playout == null)
        {
            return BaseError.New($"Playout with ID {request.PlayoutId} not found.");
        }

        string channelNumber = playout.Channel?.Number ?? await dbContext.Channels
            .Where(c => c.Id == playout.ChannelId)
            .Select(c => c.Number)
            .FirstOrDefaultAsync(cancellationToken);

        if (request.IsEnabled)
        {
            List<Playout> otherActivePlayouts = await dbContext.Playouts
                .AsNoTracking()
                .Include(p => p.ProgramSchedule)
                .Include(p => p.CalendarRules)
                .Where(p => p.ChannelId == playout.ChannelId && p.Id != playout.Id && p.IsEnabled && p.CompletedAt == null)
                .ToListAsync(cancellationToken);

            playout.IsEnabled = true;
            Option<PlayoutCollisionResult> collision = PlayoutCollision.Find(playout, otherActivePlayouts);
            if (collision.IsSome)
            {
                playout.IsEnabled = false;
                PlayoutCollisionResult conflict = (PlayoutCollisionResult)collision;
                return BaseError.New($"Conflito de agendamento: o playout colide com '{PlayoutCollision.GetPlayoutName(conflict.ConflictingPlayout)}' no canal.");
            }
        }

        playout.IsEnabled = request.IsEnabled;
        await dbContext.SaveChangesAsync(cancellationToken);

        List<string> mirrorNumbers = [];
        if (!string.IsNullOrWhiteSpace(channelNumber))
        {
            // Reavaliar canais espelho caso existam
            mirrorNumbers = await dbContext.Channels
                .AsNoTracking()
                .Where(c => c.MirrorSourceChannelId == playout.ChannelId)
                .Select(c => c.Number)
                .ToListAsync(cancellationToken);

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
                foreach (string mirrorNumber in mirrorNumbers)
                {
                    await reevaluator.ReevaluateChannelIfNeeded(mirrorNumber, cancellationToken);
                }
            }
        }

        // 2. Notificar a UI (Playouts e Timeline do canal) sem F5
        if (_mediator != null)
        {
            await _mediator.Publish(new PlayoutUpdatedNotification(playout.Id, false), cancellationToken);
        }

        if (playout.IsEnabled)
        {
            await _workerChannel.WriteAsync(new BuildPlayout(playout.Id, PlayoutBuildMode.Refresh), cancellationToken);
        }

        // Reconstruir os outros playouts do mesmo canal (janelas efetivas mudam, T11.7)
        List<int> siblingIds = await dbContext.Playouts
            .AsNoTracking()
            .Where(p => p.ChannelId == playout.ChannelId && p.Id != playout.Id && p.IsEnabled)
            .Select(p => p.Id)
            .ToListAsync(cancellationToken);

        foreach (int siblingId in siblingIds)
        {
            await _workerChannel.WriteAsync(new BuildPlayout(siblingId, PlayoutBuildMode.Refresh), cancellationToken);
        }

        if (!string.IsNullOrWhiteSpace(channelNumber))
        {
            await _workerChannel.WriteAsync(new SyncNextPlayout(channelNumber), cancellationToken);
            foreach (string mirrorNumber in mirrorNumbers)
            {
                await _workerChannel.WriteAsync(new SyncNextPlayout(mirrorNumber), cancellationToken);
            }
        }

        await _workerChannel.WriteAsync(new RefreshChannelList(), cancellationToken);

        return Unit.Default;
    }

    public Task<Either<BaseError, Unit>> Handle(
        TogglePlayoutEnabled request,
        CancellationToken cancellationToken) =>
        Handle(new UpdatePlayoutEnabledStatus(request.PlayoutId, request.IsEnabled), cancellationToken);
}
