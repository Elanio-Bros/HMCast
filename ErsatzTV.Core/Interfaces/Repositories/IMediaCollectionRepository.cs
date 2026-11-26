using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Scheduling;

namespace ErsatzTV.Core.Interfaces.Repositories;

public sealed record CollectionPageRow(int Id, string Name, bool UseCustomPlaybackOrder, int ItemCount);

public interface IMediaCollectionRepository
{
    Task<Dictionary<PlaylistItem, List<MediaItem>>> GetPlaylistItemMap(
        int playlistId,
        CancellationToken cancellationToken);

    Task<Dictionary<PlaylistItem, List<MediaItem>>> GetPlaylistItemMap(
        string name,
        CancellationToken cancellationToken);

    Task<Dictionary<PlaylistItem, List<MediaItem>>> GetPlaylistItemMap(
        Playlist playlist,
        CancellationToken cancellationToken);

    Task<Option<Collection>> GetCollectionWithCollectionItemsUntracked(int id);
    Task<List<MediaItem>> GetItems(int id);
    Task<List<MediaItem>> GetItemsFromLibrary(int libraryId);
    Task<List<MediaItem>> GetItemsFromFolder(int libraryId, string folder);
    Task<List<MediaItem>> GetCollectionItemsByName(string name, CancellationToken cancellationToken);
    Task<List<MediaItem>> GetSmartCollectionItems(int id, CancellationToken cancellationToken);
    Task<List<MediaItem>> GetSmartCollectionItemsByName(string name, CancellationToken cancellationToken);
    Task<List<MediaItem>> GetSmartCollectionItems(
        string query,
        string smartCollectionName,
        CancellationToken cancellationToken);
    Task<List<MediaItem>> GetShowItemsByShowGuids(List<string> guids);
    Task<List<MediaItem>> GetPlaylistItems(int id, CancellationToken cancellationToken);
    Task<List<Movie>> GetMovie(int id);
    Task<List<Episode>> GetEpisode(int id);
    Task<List<MusicVideo>> GetMusicVideo(int id);
    Task<List<OtherVideo>> GetOtherVideo(int id);
    Task<List<Song>> GetSong(int id);
    Task<List<Image>> GetImage(int id);
    Task<List<RemoteStream>> GetRemoteStream(int id);

    Task<List<CollectionWithItems>> GetFakeCollections(
        int? collectionId,
        int? smartCollectionId,
        CancellationToken cancellationToken);

    Task<List<int>> PlayoutIdsUsingCollection(int collectionId);
    Task<List<int>> PlayoutIdsUsingSmartCollection(int smartCollectionId);
    Task<bool> IsCustomPlaybackOrder(int collectionId);
    Task<Option<string>> GetNameFromKey(CollectionKey emptyCollection, CancellationToken cancellationToken);
    List<CollectionWithItems> GroupIntoFakeCollections(List<MediaItem> items, string fakeKey = null);
    Task<Option<Collection>> GetCollectionForCards(int id, CancellationToken cancellationToken);
    Task<List<Collection>> GetAllCollections(CancellationToken cancellationToken);
    Task<List<Playlist>> GetAllPlaylists(CancellationToken cancellationToken);
    Task<List<SmartCollection>> GetAllSmartCollections(CancellationToken cancellationToken);
    Task<Option<Collection>> GetCollectionById(int id, CancellationToken cancellationToken);
    Task<(int Count, List<CollectionPageRow> Items)> GetPagedCollections(
        string query,
        int pageNum,
        int pageSize,
        CancellationToken cancellationToken);
    Task<(int Count, List<ExternalCollection> Items)> GetPagedExternalCollections(
        string query,
        int pageNum,
        int pageSize,
        CancellationToken cancellationToken);
    Task<(int Count, List<SmartCollection> Items)> GetPagedSmartCollections(
        string query,
        int pageNum,
        int pageSize,
        CancellationToken cancellationToken);
    Task<Option<Playlist>> GetPlaylistById(int id, CancellationToken cancellationToken);
    Task<List<PlaylistItem>> GetPlaylistItemsForEdit(int playlistId, CancellationToken cancellationToken);
    Task<Option<SmartCollection>> GetSmartCollectionById(int id, CancellationToken cancellationToken);
    Task<Either<BaseError, bool>> AddItemToCollection<TMediaItem>(
        int collectionId,
        int mediaItemId,
        string notFoundError,
        CancellationToken cancellationToken) where TMediaItem : MediaItem;
    Task<Either<BaseError, List<int>>> AddItemsToCollection(
        int collectionId,
        List<int> mediaItemIds,
        CancellationToken cancellationToken);
    Task<Either<BaseError, Unit>> AddItemToPlaylist<TMediaItem>(
        int playlistId,
        int mediaItemId,
        CollectionType collectionType,
        string notFoundError,
        CancellationToken cancellationToken) where TMediaItem : MediaItem;
    Task<Either<BaseError, Unit>> AddItemsToPlaylist(
        int playlistId,
        Dictionary<CollectionType, List<int>> itemsByType,
        CancellationToken cancellationToken);
    Task<Either<BaseError, List<int>>> RemoveItemsFromCollection(
        int collectionId,
        List<int> mediaItemIds,
        CancellationToken cancellationToken);
    Task<Either<BaseError, bool>> ReorderCollectionItems(
        int collectionId,
        List<(int MediaItemId, int OrderIndex)> items,
        CancellationToken cancellationToken);
    Task<Either<BaseError, bool>> UpdateCollectionCustomOrder(
        int collectionId,
        List<(int MediaItemId, int CustomIndex)> orders,
        CancellationToken cancellationToken);
    Task<Either<BaseError, Collection>> CreateCollection(string name, CancellationToken cancellationToken);
    Task<Either<BaseError, bool>> UpdateCollection(
        int collectionId,
        string name,
        Option<bool> useCustomPlaybackOrder,
        CancellationToken cancellationToken);
    Task<Either<BaseError, List<int>>> DeleteCollection(int collectionId, CancellationToken cancellationToken);
    Task<Either<BaseError, Playlist>> CreatePlaylist(string name, CancellationToken cancellationToken);
    Task<Either<BaseError, Playlist>> UpdatePlaylist(int playlistId, string name, CancellationToken cancellationToken);
    Task<Option<BaseError>> DeletePlaylist(int playlistId, CancellationToken cancellationToken);
    Task<Either<BaseError, List<PlaylistItem>>> ReplacePlaylistItems(
        int playlistId,
        string name,
        List<PlaylistItem> items,
        CancellationToken cancellationToken);
    Task<Either<BaseError, SmartCollection>> CreateSmartCollection(
        string name,
        string query,
        CancellationToken cancellationToken);
    Task<Either<BaseError, bool>> UpdateSmartCollection(
        int id,
        string name,
        string query,
        CancellationToken cancellationToken);
    Task<Either<BaseError, Unit>> DeleteSmartCollection(int id, CancellationToken cancellationToken);
    Task<Option<MediaItem>> GetMediaItemForPreview(int mediaItemId, CancellationToken cancellationToken);
    Task<bool> CollectionOrExternalNameExists(string name, CancellationToken cancellationToken);
    Task<bool> TraktExternalCollectionExists(string externalId, CancellationToken cancellationToken);
    Task<ExternalCollection> CreateExternalCollection(
        string name,
        string description,
        ExternalCollectionProvider provider,
        string externalId,
        string url,
        bool autoSync,
        int syncFrequencyHours,
        CancellationToken cancellationToken);
    Task<Either<BaseError, Unit>> DeleteExternalCollection(
        int externalCollectionId,
        CancellationToken cancellationToken);
    Task<List<int>> GetAllExternalCollectionIds(CancellationToken cancellationToken);
    Task<List<ExternalCollection>> GetAutoSyncExternalCollections(CancellationToken cancellationToken);
    Task<Option<ExternalCollection>> GetExternalCollectionById(int id, CancellationToken cancellationToken);
    Task RecordExternalCollectionSyncFailure(int id, string errorMessage, CancellationToken cancellationToken);
    Task RecordTraktSyncFailure(string externalId, string errorMessage, CancellationToken cancellationToken);
    Task<ExternalCollection> SyncTraktExternalCollection(
        string externalId,
        string url,
        string name,
        string description,
        int syncFrequencyHours,
        bool autoSync,
        List<(int MediaItemId, int Rank)> items,
        CancellationToken cancellationToken);
    Task<Option<int>> IdentifyTraktMovie(
        List<string> guids,
        string title,
        int? year,
        CancellationToken cancellationToken);
    Task<Option<int>> IdentifyTraktShow(
        List<string> guids,
        string title,
        int? year,
        CancellationToken cancellationToken);
    Task<Option<int>> IdentifyTraktSeason(
        List<string> guids,
        string title,
        int? season,
        CancellationToken cancellationToken);
    Task<Option<int>> IdentifyTraktEpisode(
        List<string> guids,
        string title,
        int? season,
        int? episode,
        CancellationToken cancellationToken);
}
