using ErsatzTV.Core.Interfaces.Locking;

namespace ErsatzTV.Application.Locking;

public enum EntityLockKind
{
    Playout = 0,
    Library = 1,
    Plex = 2,
    EmbyCollections = 3,
    JellyfinCollections = 4,
    PlexCollections = 5,
    TroubleshootingPlayback = 6
}

public record GetEntityLockStateQuery(EntityLockKind Kind, int? EntityId = null) : IRequest<bool>;

public class GetEntityLockStateQueryHandler(IEntityLocker entityLocker)
    : IRequestHandler<GetEntityLockStateQuery, bool>
{
    public Task<bool> Handle(GetEntityLockStateQuery request, CancellationToken cancellationToken)
    {
        bool isLocked = request.Kind switch
        {
            EntityLockKind.Playout => request.EntityId.HasValue && entityLocker.IsPlayoutLocked(request.EntityId.Value),
            EntityLockKind.Library => request.EntityId.HasValue && entityLocker.IsLibraryLocked(request.EntityId.Value),
            EntityLockKind.Plex => entityLocker.IsPlexLocked(),
            EntityLockKind.EmbyCollections => entityLocker.AreEmbyCollectionsLocked(),
            EntityLockKind.JellyfinCollections => entityLocker.AreJellyfinCollectionsLocked(),
            EntityLockKind.PlexCollections => entityLocker.ArePlexCollectionsLocked(),
            EntityLockKind.TroubleshootingPlayback => entityLocker.IsTroubleshootingPlaybackLocked(),
            _ => false
        };

        return Task.FromResult(isLocked);
    }
}
