using ErsatzTV.Core.Domain;

namespace ErsatzTV.Core.Interfaces.Repositories;

public interface ILibraryRepository
{
    Task<LibraryPath> Add(LibraryPath libraryPath);
    Task<Option<Library>> GetLibrary(int libraryId);
    Task<Option<LocalLibrary>> GetLocal(int libraryId);
    Task<List<Library>> GetAll();
    Task<Unit> UpdateLastScan(Library library);
    Task<Unit> UpdateLastScan(LibraryPath libraryPath);
    Task<List<LibraryPath>> GetLocalPaths(int libraryId);
    Task<int> CountMediaItemsByPath(int libraryPathId);
    Task SetEtag(LibraryPath libraryPath, Option<LibraryFolder> knownFolder, string path, string etag);
    Task CleanEtagsForLibraryPath(LibraryPath libraryPath);
    Task<Option<int>> GetParentFolderId(LibraryPath libraryPath, string folder, CancellationToken cancellationToken);
    Task<LibraryFolder> GetOrAddFolder(LibraryPath libraryPath, Option<int> maybeParentFolder, string folder);
    Task UpdateLibraryFolderId(MediaFile mediaFile, int libraryFolderId);
    Task UpdatePath(LibraryPath libraryPath, string normalizedLibraryPath);
    Task<List<LocalLibrary>> GetAllLocalWithPaths(CancellationToken cancellationToken);
    Task<Option<LocalMediaSource>> GetDefaultLocalMediaSource(CancellationToken cancellationToken);
    Task<LocalLibrary> AddLocalLibrary(LocalLibrary library, CancellationToken cancellationToken);
    Task<Option<LocalLibrary>> GetLocalLibraryWithPaths(int id, CancellationToken cancellationToken);
    Task<(int ChangeCount, List<int> RemovedItemIds)> UpdateLocalLibrary(
        int id,
        string name,
        List<LibraryPath> toAdd,
        System.Collections.Generic.HashSet<int> toRemoveIds,
        CancellationToken cancellationToken);
    Task<List<int>> GetMediaItemIdsForLibrary(int libraryId, CancellationToken cancellationToken);
    Task DeleteLocalLibrary(LocalLibrary localLibrary, CancellationToken cancellationToken);
    Task<Option<LibraryPath>> GetLibraryPathWithLibrary(int libraryPathId, CancellationToken cancellationToken);
    Task MoveLibraryPath(LibraryPath libraryPath, int targetLibraryId, CancellationToken cancellationToken);
    Task<List<int>> GetMediaItemIdsForLibraryPath(int libraryPathId, CancellationToken cancellationToken);
    Task<string> GetMediaItemPath(MediaItem mediaItem, CancellationToken cancellationToken);
    Task<Option<Library>> GetLibrary(int libraryId, CancellationToken cancellationToken);
    Task<Option<Library>> GetLibraryWithPaths(int libraryId, CancellationToken cancellationToken);
    Task<Option<LibraryFolder>> GetLibraryFolderWithPath(int folderId, CancellationToken cancellationToken);
    Task<List<LibraryFolder>> GetLibraryFoldersByPathIds(List<int> libraryPathIds, CancellationToken cancellationToken);
    Task<int> CountMediaItemsByLibrary(int libraryId, CancellationToken cancellationToken);
    Task<(List<int> EmbyIds, List<int> JellyfinIds, List<int> PlexIds)> GetExternalCollectionSourceIds(
        CancellationToken cancellationToken);
    Task<Dictionary<int, List<int>>> GetDirectMediaItemIdsByFolder(
        List<int> folderIds,
        CancellationToken cancellationToken);
    Task<List<int>> GetDistinctMediaItemIdsInFolders(List<int> folderIds, CancellationToken cancellationToken);
    Task<List<MovieMetadata>> GetMoviesForFolderCards(List<int> itemIds, CancellationToken cancellationToken);
    Task<List<EpisodeMetadata>> GetEpisodesForFolderCards(List<int> itemIds, CancellationToken cancellationToken);
    Task<List<OtherVideoMetadata>> GetOtherVideosForFolderCards(List<int> itemIds, CancellationToken cancellationToken);
    Task<List<MusicVideoMetadata>> GetMusicVideosForFolderCards(List<int> itemIds, CancellationToken cancellationToken);
    Task<List<SongMetadata>> GetSongsForFolderCards(List<int> itemIds, CancellationToken cancellationToken);
    Task<List<ImageMetadata>> GetImagesForFolderCards(List<int> itemIds, CancellationToken cancellationToken);
    Task<List<string>> GetLibraryPathStrings(int libraryId, CancellationToken cancellationToken);
}
