using ErsatzTV.Application.MediaCards;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using static ErsatzTV.Application.MediaCards.Mapper;

namespace ErsatzTV.Application.Libraries;

public class GetLibraryFolderContentsHandler(
    ILibraryRepository libraryRepository,
    IMediaSourceRepository mediaSourceRepository)
    : IRequestHandler<GetLibraryFolderContents, LibraryFolderContentsViewModel>
{
    public async Task<LibraryFolderContentsViewModel> Handle(
        GetLibraryFolderContents request,
        CancellationToken cancellationToken)
    {
        Option<Library> maybeLibrary = await libraryRepository.GetLibraryWithPaths(request.LibraryId, cancellationToken);

        if (maybeLibrary.IsNone)
        {
            return null;
        }

        Library library = maybeLibrary.First();

        var libraryPathIds = library.Paths.Select(p => p.Id).ToList();

        List<LibraryFolder> allFolders = await libraryRepository.GetLibraryFoldersByPathIds(
            libraryPathIds,
            cancellationToken);

        int totalItemsInLibrary = 0;
        try
        {
            totalItemsInLibrary = await libraryRepository.CountMediaItemsByLibrary(
                request.LibraryId,
                cancellationToken);
        }
        catch
        {
            // fallback if table query fails
        }

        // Direct item count per folder
        var allFolderIds = allFolders.Select(f => f.Id).ToList();
        var directCounts = new System.Collections.Generic.Dictionary<int, int>();
        var directItemsByFolder = new System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<int>>();

        if (allFolderIds.Count > 0)
        {
            try
            {
                directItemsByFolder = await libraryRepository.GetDirectMediaItemIdsByFolder(
                    allFolderIds,
                    cancellationToken);

                directCounts = directItemsByFolder.ToDictionary(k => k.Key, v => v.Value.Count);
            }
            catch
            {
                // fallback
            }
        }

        System.Collections.Generic.HashSet<int> GetMediaItemIdsRecursive(int folderId)
        {
            var set = new System.Collections.Generic.HashSet<int>();
            if (directItemsByFolder.TryGetValue(folderId, out var direct))
            {
                foreach (var id in direct)
                {
                    set.Add(id);
                }
            }
            foreach (var child in allFolders.Where(f => f.ParentId == folderId && f.Id != folderId))
            {
                foreach (var id in GetMediaItemIdsRecursive(child.Id))
                {
                    set.Add(id);
                }
            }
            return set;
        }

        int GetTotalItemCountRecursive(int folderId)
        {
            int count = directCounts.GetValueOrDefault(folderId, 0);
            foreach (var child in allFolders.Where(f => f.ParentId == folderId && f.Id != folderId))
            {
                count += GetTotalItemCountRecursive(child.Id);
            }
            return count;
        }

        LibraryFolder currentFolder = null;
        int? currentFolderId = null;
        string currentFolderName = library.Name;
        string currentFolderPath = string.Empty;
        int? parentFolderId = null;

        var breadcrumbs = new List<LibraryFolderBreadcrumbViewModel>
        {
            new(null, library.Name)
        };

        List<LibraryFolder> subFolderEntities;

        if (request.FolderId.HasValue)
        {
            currentFolder = allFolders.FirstOrDefault(f => f.Id == request.FolderId.Value);
            if (currentFolder != null)
            {
                currentFolderId = currentFolder.Id;
                currentFolderName = GetFolderName(currentFolder.Path);
                currentFolderPath = currentFolder.Path;
                parentFolderId = currentFolder.ParentId;

                // Build breadcrumbs walking up (protect against loops)
                var ancestors = new List<LibraryFolder>();
                var visited = new System.Collections.Generic.HashSet<int> { currentFolder.Id };
                var curr = currentFolder;
                while (curr != null && curr.ParentId.HasValue && !visited.Contains(curr.ParentId.Value))
                {
                    var parent = allFolders.FirstOrDefault(f => f.Id == curr.ParentId.Value);
                    if (parent != null)
                    {
                        visited.Add(parent.Id);
                        ancestors.Insert(0, parent);
                    }
                    curr = parent;
                }

                foreach (var ancestor in ancestors)
                {
                    breadcrumbs.Add(new(ancestor.Id, GetFolderName(ancestor.Path)));
                }

                breadcrumbs.Add(new(currentFolder.Id, currentFolderName));

                subFolderEntities = allFolders.Where(f => f.ParentId == currentFolder.Id && f.Id != currentFolder.Id).OrderBy(f => f.Path).ToList();
            }
            else
            {
                subFolderEntities = [];
            }
        }
        else
        {
            // Root view
            var topFolders = allFolders.Where(f => f.ParentId == null).ToList();
            if (topFolders.Count == 1)
            {
                // Single root folder represents the library path
                var singleRoot = topFolders[0];
                currentFolderId = singleRoot.Id;
                currentFolderPath = singleRoot.Path;
                currentFolder = singleRoot;
                subFolderEntities = allFolders.Where(f => f.ParentId == singleRoot.Id && f.Id != singleRoot.Id).OrderBy(f => f.Path).ToList();
            }
            else
            {
                subFolderEntities = topFolders.OrderBy(f => f.Path).ToList();
            }
        }

        var subFolders = subFolderEntities.Select(sf => new LibrarySubFolderViewModel(
            sf.Id,
            GetFolderName(sf.Path),
            sf.Path,
            directCounts.GetValueOrDefault(sf.Id, 0),
            GetTotalItemCountRecursive(sf.Id),
            allFolders.Count(f => f.ParentId == sf.Id && f.Id != sf.Id),
            GetMediaItemIdsRecursive(sf.Id)
        )).ToList();

        // Load items for currentFolderId
        List<MediaCardViewModel> items = [];
        if (currentFolderId.HasValue)
        {
            var folderSet = new System.Collections.Generic.HashSet<int> { currentFolderId.Value };
            items = await LoadMediaItemsForFolders(
                libraryRepository,
                mediaSourceRepository,
                library.MediaKind,
                folderSet,
                cancellationToken);
        }

        return new LibraryFolderContentsViewModel(
            library.Id,
            library.Name,
            library.MediaKind,
            currentFolderId,
            currentFolderName,
            currentFolderPath,
            parentFolderId,
            breadcrumbs,
            subFolders,
            items,
            totalItemsInLibrary);
    }

    public static async Task<List<MediaCardViewModel>> LoadMediaItemsForFolders(
        ILibraryRepository libraryRepository,
        IMediaSourceRepository mediaSourceRepository,
        LibraryMediaKind mediaKind,
        System.Collections.Generic.HashSet<int> folderIds,
        CancellationToken cancellationToken)
    {
        Option<JellyfinMediaSource> maybeJellyfin = await mediaSourceRepository
            .GetAllJellyfin(cancellationToken)
            .Map(list => list.HeadOrNone());
        Option<EmbyMediaSource> maybeEmby = await mediaSourceRepository
            .GetAllEmby(cancellationToken)
            .Map(list => list.HeadOrNone());

        List<MediaCardViewModel> items = [];

        var folderList = folderIds.ToList();
        if (folderList.Count == 0)
        {
            return items;
        }

        List<int> itemIds = await libraryRepository.GetDistinctMediaItemIdsInFolders(folderList, cancellationToken);

        if (itemIds.Count == 0)
        {
            return items;
        }

        switch (mediaKind)
        {
            case LibraryMediaKind.Movies:
            {
                List<MovieMetadata> movies = await libraryRepository.GetMoviesForFolderCards(itemIds, cancellationToken);
                items.AddRange(movies.Select(m => ProjectToViewModel(m, maybeJellyfin, maybeEmby)));
                break;
            }
            case LibraryMediaKind.Shows:
            {
                List<EpisodeMetadata> episodes = await libraryRepository.GetEpisodesForFolderCards(itemIds, cancellationToken);
                items.AddRange(episodes.Select(e => ProjectToViewModel(e, maybeJellyfin, maybeEmby, false, string.Empty)));
                break;
            }
            case LibraryMediaKind.OtherVideos:
            {
                List<OtherVideoMetadata> otherVideos = await libraryRepository.GetOtherVideosForFolderCards(itemIds, cancellationToken);
                items.AddRange(otherVideos.Select(ProjectToViewModel));
                break;
            }
            case LibraryMediaKind.MusicVideos:
            {
                List<MusicVideoMetadata> musicVideos = await libraryRepository.GetMusicVideosForFolderCards(itemIds, cancellationToken);
                items.AddRange(musicVideos.Select(mv => ProjectToViewModel(mv, string.Empty)));
                break;
            }
            case LibraryMediaKind.Songs:
            {
                List<SongMetadata> songs = await libraryRepository.GetSongsForFolderCards(itemIds, cancellationToken);
                items.AddRange(songs.Select(ProjectToViewModel));
                break;
            }
            case LibraryMediaKind.Images:
            {
                List<ImageMetadata> images = await libraryRepository.GetImagesForFolderCards(itemIds, cancellationToken);
                items.AddRange(images.Select(ProjectToViewModel));
                break;
            }
        }

        return items;
    }

    private static string GetFolderName(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        string trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string name = Path.GetFileName(trimmed);
        return string.IsNullOrWhiteSpace(name) ? path : name;
    }
}
