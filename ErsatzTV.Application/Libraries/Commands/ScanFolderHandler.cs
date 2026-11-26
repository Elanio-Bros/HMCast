using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using ErsatzTV.Application.Emby;
using ErsatzTV.Application.Jellyfin;
using ErsatzTV.Application.MediaSources;
using ErsatzTV.Application.Plex;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Locking;
using ErsatzTV.Core.Interfaces.Repositories;
using LanguageExt;
using MediatR;
using Microsoft.Extensions.Logging;

namespace ErsatzTV.Application.Libraries;

public class ScanFolderHandler(
    ILibraryRepository libraryRepository,
    ChannelWriter<IScannerBackgroundServiceRequest> scannerWorkerChannel,
    IEntityLocker locker,
    ILogger<ScanFolderHandler> logger)
    : IRequestHandler<ScanFolder, Either<BaseError, string>>
{
    public async Task<Either<BaseError, string>> Handle(ScanFolder request, CancellationToken cancellationToken)
    {
        Option<Library> maybeLibrary = await libraryRepository.GetLibrary(request.LibraryId, cancellationToken);
        if (maybeLibrary.IsNone)
        {
            return BaseError.New($"Library {request.LibraryId} does not exist");
        }

        Library library = maybeLibrary.First();

        Option<LibraryFolder> maybeFolder = await libraryRepository.GetLibraryFolderWithPath(
            request.FolderId,
            cancellationToken);

        if (maybeFolder.IsNone)
        {
            return BaseError.New($"Folder {request.FolderId} does not exist");
        }

        LibraryFolder folder = maybeFolder.First();

        if (folder.LibraryPath == null || folder.LibraryPath.LibraryId != request.LibraryId)
        {
            return BaseError.New($"Folder {request.FolderId} does not belong to library {request.LibraryId}");
        }

        logger.LogInformation(
            "Scanning folder {FolderPath} (id: {FolderId}) in library {LibraryId}",
            folder.Path,
            folder.Id,
            request.LibraryId);

        if (!locker.LockLibrary(request.LibraryId))
        {
            logger.LogWarning("Library {LibraryId} is already being scanned", request.LibraryId);
            return BaseError.New($"Library {request.LibraryId} is already being scanned");
        }

        switch (library)
        {
            case LocalLibrary:
                await scannerWorkerChannel.WriteAsync(new ForceScanLocalLibrary(library.Id), cancellationToken);
                break;
            case PlexLibrary:
                await scannerWorkerChannel.WriteAsync(new ForceSynchronizePlexLibraryById(library.Id, false), cancellationToken);
                break;
            case JellyfinLibrary:
                await scannerWorkerChannel.WriteAsync(new ForceSynchronizeJellyfinLibraryById(library.Id, false), cancellationToken);
                break;
            case EmbyLibrary:
                await scannerWorkerChannel.WriteAsync(new ForceSynchronizeEmbyLibraryById(library.Id, false), cancellationToken);
                break;
        }

        return $"Scanning folder {folder.Path}";
    }
}
