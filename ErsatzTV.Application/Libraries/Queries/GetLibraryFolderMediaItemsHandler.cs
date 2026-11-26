using ErsatzTV.Application.MediaCards;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.Libraries;

public class GetLibraryFolderMediaItemsHandler(
    ILibraryRepository libraryRepository,
    IMediaSourceRepository mediaSourceRepository)
    : IRequestHandler<GetLibraryFolderMediaItems, List<MediaCardViewModel>>
{
    public async Task<List<MediaCardViewModel>> Handle(
        GetLibraryFolderMediaItems request,
        CancellationToken cancellationToken)
    {
        Option<Library> maybeLibrary = await libraryRepository.GetLibraryWithPaths(request.LibraryId, cancellationToken);

        if (maybeLibrary.IsNone)
        {
            return [];
        }

        Library library = maybeLibrary.First();

        var libraryPathIds = library.Paths.Select(p => p.Id).ToList();

        List<LibraryFolder> allFolders = await libraryRepository.GetLibraryFoldersByPathIds(
            libraryPathIds,
            cancellationToken);

        // Collect request.FolderId and all descendant folder IDs
        var targetFolderIds = new System.Collections.Generic.HashSet<int> { request.FolderId };
        var queue = new Queue<int>();
        queue.Enqueue(request.FolderId);
        while (queue.Count > 0)
        {
            int current = queue.Dequeue();
            foreach (var child in allFolders.Where(f => f.ParentId == current))
            {
                if (targetFolderIds.Add(child.Id))
                {
                    queue.Enqueue(child.Id);
                }
            }
        }

        return await GetLibraryFolderContentsHandler.LoadMediaItemsForFolders(
            libraryRepository,
            mediaSourceRepository,
            library.MediaKind,
            targetFolderIds,
            cancellationToken);
    }
}
