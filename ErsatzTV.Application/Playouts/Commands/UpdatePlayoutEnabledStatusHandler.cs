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

namespace ErsatzTV.Application.Playouts;

public class UpdatePlayoutEnabledStatusHandler :
    IRequestHandler<UpdatePlayoutEnabledStatus, Either<BaseError, Unit>>,
    IRequestHandler<TogglePlayoutEnabled, Either<BaseError, Unit>>
{
    private readonly IDbContextFactory<TvContext> _dbContextFactory;
    private readonly ChannelWriter<IBackgroundServiceRequest> _workerChannel;
    private readonly IFFmpegSegmenterService _ffmpegSegmenterService;
    private readonly IMediator _mediator;
    private readonly ErsatzTV.Core.Interfaces.Streaming.IChannelPreCacheService _channelPreCacheService;

    public UpdatePlayoutEnabledStatusHandler(
        IDbContextFactory<TvContext> dbContextFactory,
        ChannelWriter<IBackgroundServiceRequest> workerChannel,
        IFFmpegSegmenterService ffmpegSegmenterService = null,
        IMediator mediator = null,
        ErsatzTV.Core.Interfaces.Streaming.IChannelPreCacheService channelPreCacheService = null)
    {
        _dbContextFactory = dbContextFactory;
        _workerChannel = workerChannel;
        _ffmpegSegmenterService = ffmpegSegmenterService;
        _mediator = mediator;
        _channelPreCacheService = channelPreCacheService;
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

        // 1. Notificar imediatamente o streaming para reavaliar o canal afetado (T11.18 / T12.6)
        if (!string.IsNullOrWhiteSpace(channelNumber))
        {
            _channelPreCacheService?.Invalidate(channelNumber);
            if (_ffmpegSegmenterService != null)
            {
                await _ffmpegSegmenterService.ReevaluateChannel(channelNumber, cancellationToken);
            }

            // Reavaliar canais espelho caso existam
            List<string> mirrorNumbers = await dbContext.Channels
                .AsNoTracking()
                .Where(c => c.MirrorSourceChannelId == playout.ChannelId)
                .Select(c => c.Number)
                .ToListAsync(cancellationToken);

            foreach (string mirrorNumber in mirrorNumbers)
            {
                _channelPreCacheService?.Invalidate(mirrorNumber);
                if (_ffmpegSegmenterService != null)
                {
                    await _ffmpegSegmenterService.ReevaluateChannel(mirrorNumber, cancellationToken);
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
            await _workerChannel.WriteAsync(new BuildPlayout(siblingId, PlayoutBuildMode.Reset), cancellationToken);
        }

        await _workerChannel.WriteAsync(new RefreshChannelList(), cancellationToken);

        return Unit.Default;
    }

    public Task<Either<BaseError, Unit>> Handle(
        TogglePlayoutEnabled request,
        CancellationToken cancellationToken) =>
        Handle(new UpdatePlayoutEnabledStatus(request.PlayoutId, request.IsEnabled), cancellationToken);
}
