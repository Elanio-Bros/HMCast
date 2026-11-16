using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using ErsatzTV.Application.Channels;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Scheduling;
using ErsatzTV.Infrastructure.Data;
using LanguageExt;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ErsatzTV.Application.Playouts;

public class UpdatePlayoutEnabledStatusHandler(
    IDbContextFactory<TvContext> dbContextFactory,
    ChannelWriter<IBackgroundServiceRequest> workerChannel)
    : IRequestHandler<UpdatePlayoutEnabledStatus, Either<BaseError, Unit>>,
      IRequestHandler<TogglePlayoutEnabled, Either<BaseError, Unit>>
{
    public async Task<Either<BaseError, Unit>> Handle(
        UpdatePlayoutEnabledStatus request,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        Playout playout = await dbContext.Playouts
            .Include(p => p.CalendarRules)
            .Include(p => p.ProgramSchedule)
            .FirstOrDefaultAsync(p => p.Id == request.PlayoutId, cancellationToken);

        if (playout == null)
        {
            return BaseError.New($"Playout with ID {request.PlayoutId} not found.");
        }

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

        if (playout.IsEnabled)
        {
            await workerChannel.WriteAsync(new BuildPlayout(playout.Id, PlayoutBuildMode.Refresh), cancellationToken);
        }

        // Reconstruir os outros playouts do mesmo canal (janelas efetivas mudam, T11.7)
        List<int> siblingIds = await dbContext.Playouts
            .AsNoTracking()
            .Where(p => p.ChannelId == playout.ChannelId && p.Id != playout.Id && p.IsEnabled)
            .Select(p => p.Id)
            .ToListAsync(cancellationToken);

        foreach (int siblingId in siblingIds)
        {
            await workerChannel.WriteAsync(new BuildPlayout(siblingId, PlayoutBuildMode.Reset), cancellationToken);
        }

        await workerChannel.WriteAsync(new RefreshChannelList(), cancellationToken);

        return Unit.Default;
    }

    public Task<Either<BaseError, Unit>> Handle(
        TogglePlayoutEnabled request,
        CancellationToken cancellationToken) =>
        Handle(new UpdatePlayoutEnabledStatus(request.PlayoutId, request.IsEnabled), cancellationToken);
}
