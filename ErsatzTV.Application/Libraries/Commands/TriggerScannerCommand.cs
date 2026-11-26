using System.Threading.Channels;
using ErsatzTV.Application.Emby;
using ErsatzTV.Application.Jellyfin;
using ErsatzTV.Application.MediaSources;
using ErsatzTV.Application.Plex;
using ErsatzTV.Core.Interfaces.Locking;

namespace ErsatzTV.Application.Libraries;

public enum ScannerActionKind
{
    ScanLocalLibrary = 0,
    SynchronizeEmbyLibraries = 1,
    SynchronizeEmbyLibraryIfNeeded = 2,
    ForceSynchronizeEmbyLibrary = 3,
    SynchronizeEmbyCollections = 4,
    SynchronizeJellyfinLibraries = 5,
    SynchronizeJellyfinLibraryIfNeeded = 6,
    ForceSynchronizeJellyfinLibrary = 7,
    SynchronizeJellyfinCollections = 8,
    SynchronizePlexLibraries = 9,
    SynchronizePlexLibraryIfNeeded = 10,
    ForceSynchronizePlexLibrary = 11,
    SynchronizePlexCollections = 12
}

public record TriggerScannerCommand(
    ScannerActionKind Action,
    int MediaSourceId = 0,
    int LibraryId = 0,
    bool DeepScan = false) : IRequest<bool>;

public class TriggerScannerCommandHandler(
    ChannelWriter<IScannerBackgroundServiceRequest> scannerWorkerChannel,
    IEntityLocker entityLocker)
    : IRequestHandler<TriggerScannerCommand, bool>
{
    public async Task<bool> Handle(TriggerScannerCommand request, CancellationToken cancellationToken)
    {
        switch (request.Action)
        {
            case ScannerActionKind.ScanLocalLibrary:
                if (!entityLocker.LockLibrary(request.LibraryId))
                {
                    return false;
                }

                await scannerWorkerChannel.WriteAsync(
                    new ForceScanLocalLibrary(request.LibraryId, request.DeepScan),
                    cancellationToken);
                return true;

            case ScannerActionKind.SynchronizeEmbyLibraries:
                await scannerWorkerChannel.WriteAsync(
                    new SynchronizeEmbyLibraries(request.MediaSourceId),
                    cancellationToken);
                return true;

            case ScannerActionKind.SynchronizeEmbyLibraryIfNeeded:
                await scannerWorkerChannel.WriteAsync(
                    new SynchronizeEmbyLibraries(request.MediaSourceId),
                    cancellationToken);
                await scannerWorkerChannel.WriteAsync(
                    new SynchronizeEmbyLibraryByIdIfNeeded(request.LibraryId),
                    cancellationToken);
                return true;

            case ScannerActionKind.ForceSynchronizeEmbyLibrary:
                if (!entityLocker.LockLibrary(request.LibraryId))
                {
                    return false;
                }

                await scannerWorkerChannel.WriteAsync(
                    new SynchronizeEmbyLibraries(request.MediaSourceId),
                    cancellationToken);
                await scannerWorkerChannel.WriteAsync(
                    new ForceSynchronizeEmbyLibraryById(request.LibraryId, request.DeepScan),
                    cancellationToken);
                return true;

            case ScannerActionKind.SynchronizeEmbyCollections:
                if (!entityLocker.LockEmbyCollections())
                {
                    return false;
                }

                await scannerWorkerChannel.WriteAsync(
                    new SynchronizeEmbyCollections(request.MediaSourceId, true, request.DeepScan),
                    cancellationToken);
                return true;

            case ScannerActionKind.SynchronizeJellyfinLibraries:
                await scannerWorkerChannel.WriteAsync(
                    new SynchronizeJellyfinLibraries(request.MediaSourceId),
                    cancellationToken);
                return true;

            case ScannerActionKind.SynchronizeJellyfinLibraryIfNeeded:
                await scannerWorkerChannel.WriteAsync(
                    new SynchronizeJellyfinLibraries(request.MediaSourceId),
                    cancellationToken);
                await scannerWorkerChannel.WriteAsync(
                    new SynchronizeJellyfinLibraryByIdIfNeeded(request.LibraryId),
                    cancellationToken);
                return true;

            case ScannerActionKind.ForceSynchronizeJellyfinLibrary:
                if (!entityLocker.LockLibrary(request.LibraryId))
                {
                    return false;
                }

                await scannerWorkerChannel.WriteAsync(
                    new SynchronizeJellyfinLibraries(request.MediaSourceId),
                    cancellationToken);
                await scannerWorkerChannel.WriteAsync(
                    new ForceSynchronizeJellyfinLibraryById(request.LibraryId, request.DeepScan),
                    cancellationToken);
                return true;

            case ScannerActionKind.SynchronizeJellyfinCollections:
                if (!entityLocker.LockJellyfinCollections())
                {
                    return false;
                }

                await scannerWorkerChannel.WriteAsync(
                    new SynchronizeJellyfinCollections(request.MediaSourceId, true, request.DeepScan),
                    cancellationToken);
                return true;

            case ScannerActionKind.SynchronizePlexLibraries:
                await scannerWorkerChannel.WriteAsync(
                    new SynchronizePlexLibraries(request.MediaSourceId),
                    cancellationToken);
                return true;

            case ScannerActionKind.SynchronizePlexLibraryIfNeeded:
                await scannerWorkerChannel.WriteAsync(
                    new SynchronizePlexLibraryByIdIfNeeded(request.LibraryId),
                    cancellationToken);
                await scannerWorkerChannel.WriteAsync(
                    new SynchronizePlexNetworks(request.LibraryId, false),
                    cancellationToken);
                return true;

            case ScannerActionKind.ForceSynchronizePlexLibrary:
                if (!entityLocker.LockLibrary(request.LibraryId))
                {
                    return false;
                }

                await scannerWorkerChannel.WriteAsync(
                    new SynchronizePlexLibraries(request.MediaSourceId),
                    cancellationToken);
                await scannerWorkerChannel.WriteAsync(
                    new ForceSynchronizePlexLibraryById(request.LibraryId, request.DeepScan),
                    cancellationToken);
                await scannerWorkerChannel.WriteAsync(
                    new SynchronizePlexNetworks(request.LibraryId, true),
                    cancellationToken);
                return true;

            case ScannerActionKind.SynchronizePlexCollections:
                if (!entityLocker.LockPlexCollections())
                {
                    return false;
                }

                await scannerWorkerChannel.WriteAsync(
                    new SynchronizePlexCollections(request.MediaSourceId, true, request.DeepScan),
                    cancellationToken);
                return true;

            default:
                return false;
        }
    }
}
