using ErsatzTV.Core.Interfaces.Locking;

namespace ErsatzTV.Application.Locking;

public record GetLockedPlayoutsQuery(IReadOnlyCollection<int> PlayoutIds) : IRequest<System.Collections.Generic.HashSet<int>>;

public class GetLockedPlayoutsQueryHandler(IEntityLocker entityLocker)
    : IRequestHandler<GetLockedPlayoutsQuery, System.Collections.Generic.HashSet<int>>
{
    public Task<System.Collections.Generic.HashSet<int>> Handle(
        GetLockedPlayoutsQuery request,
        CancellationToken cancellationToken)
    {
        var lockedIds = new System.Collections.Generic.HashSet<int>();
        foreach (int playoutId in request.PlayoutIds)
        {
            if (entityLocker.IsPlayoutLocked(playoutId))
            {
                lockedIds.Add(playoutId);
            }
        }

        return Task.FromResult(lockedIds);
    }
}
