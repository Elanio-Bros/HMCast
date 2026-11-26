using ErsatzTV.Core.Interfaces.Locking;
using ErsatzTV.Core.Interfaces.Metadata;

namespace ErsatzTV.Application.Libraries;

public record LibrariesLockAndProgressResult(
    System.Collections.Generic.HashSet<int> LockedLibraryIds,
    Dictionary<int, int> ProgressByLibrary,
    bool AreEmbyCollectionsLocked,
    bool AreJellyfinCollectionsLocked,
    bool ArePlexCollectionsLocked);

public record GetLibrariesLockAndProgressQuery(IReadOnlyCollection<int> LibraryIds)
    : IRequest<LibrariesLockAndProgressResult>;

public class GetLibrariesLockAndProgressQueryHandler(
    IEntityLocker entityLocker,
    IScannerProxyService scannerProxyService)
    : IRequestHandler<GetLibrariesLockAndProgressQuery, LibrariesLockAndProgressResult>
{
    public Task<LibrariesLockAndProgressResult> Handle(
        GetLibrariesLockAndProgressQuery request,
        CancellationToken cancellationToken)
    {
        var lockedLibraryIds = new System.Collections.Generic.HashSet<int>();
        var progressByLibrary = new Dictionary<int, int>();

        foreach (int libraryId in request.LibraryIds)
        {
            if (entityLocker.IsLibraryLocked(libraryId))
            {
                lockedLibraryIds.Add(libraryId);
            }

            decimal progress = scannerProxyService.GetProgress(libraryId).IfNone(0);
            progressByLibrary[libraryId] = (int)(progress * 100);
        }

        return Task.FromResult(new LibrariesLockAndProgressResult(
            lockedLibraryIds,
            progressByLibrary,
            entityLocker.AreEmbyCollectionsLocked(),
            entityLocker.AreJellyfinCollectionsLocked(),
            entityLocker.ArePlexCollectionsLocked()));
    }
}
