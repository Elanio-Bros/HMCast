using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Extensions;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Scheduling;

namespace ErsatzTV.Core.Tests.Fakes;

public class FakeMediaCollectionRepository : IMediaCollectionRepository
{
    private readonly Map<int, List<MediaItem>> _data;
    private readonly Map<int, Dictionary<PlaylistItem, List<MediaItem>>> _playlists;

    public FakeMediaCollectionRepository(
        Map<int, List<MediaItem>> data,
        Map<int, Dictionary<PlaylistItem, List<MediaItem>>> playlists = default)
    {
        _data = data;
        _playlists = playlists;
    }

    public Task<Dictionary<PlaylistItem, List<MediaItem>>> GetPlaylistItemMap(
        int playlistId,
        CancellationToken cancellationToken) =>
        _playlists[playlistId].AsTask();

    public Task<Dictionary<PlaylistItem, List<MediaItem>>> GetPlaylistItemMap(
        string name,
        CancellationToken cancellationToken) =>
        Task.FromResult(new Dictionary<PlaylistItem, List<MediaItem>>());

    public Task<Dictionary<PlaylistItem, List<MediaItem>>> GetPlaylistItemMap(
        Playlist playlist,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<Option<Collection>> GetCollectionWithCollectionItemsUntracked(int id)
    {
        Option<Collection> result = _data.Find(id).Map(items => new Collection
        {
            Id = id,
            CollectionItems = items.Select((mi, idx) => new CollectionItem
            {
                CollectionId = id,
                MediaItemId = mi.Id,
                OrderIndex = idx
            }).ToList()
        });

        return Task.FromResult(result);
    }

    public Task<List<MediaItem>> GetItems(int id) => _data[id].ToList().AsTask();
    public Task<List<MediaItem>> GetItemsFromLibrary(int libraryId) =>
        _data.Find(libraryId).Match(items => items.ToList().AsTask(), () => Task.FromResult(new List<MediaItem>()));

    public Task<List<MediaItem>> GetItemsFromFolder(int libraryId, string folder)
    {
        List<MediaItem> all = _data.Find(libraryId).Match(items => items.ToList(), () => new List<MediaItem>());
        if (string.IsNullOrWhiteSpace(folder))
        {
            return Task.FromResult(all);
        }

        string normalizedFolder = folder.Replace('\\', '/').Trim('/');
        var filtered = all.Where(item =>
        {
            string path = item.GetPath().Replace('\\', '/').Trim('/');
            return path.Equals(normalizedFolder, StringComparison.OrdinalIgnoreCase) ||
                   path.StartsWith(normalizedFolder + "/", StringComparison.OrdinalIgnoreCase);
        })
        .OrderBy(item => item.GetPath().Replace('\\', '/'), ErsatzTV.Core.Comparison.NaturalStringComparer.OrdinalIgnoreCase)
        .ToList();

        return Task.FromResult(filtered);
    }
    public Task<List<MediaItem>> GetCollectionItemsByName(string name, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<List<MediaItem>> GetSmartCollectionItems(int id, CancellationToken cancellationToken) => _data[id].ToList().AsTask();
    public Task<List<MediaItem>> GetSmartCollectionItemsByName(string name, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<List<MediaItem>> GetSmartCollectionItems(
        string query,
        string smartCollectionName,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException();
    public Task<List<MediaItem>> GetShowItemsByShowGuids(List<string> guids) => throw new NotSupportedException();
    public Task<List<MediaItem>> GetPlaylistItems(int id, CancellationToken cancellationToken) =>
        _playlists[id].Values.SelectMany(items => items).DistinctBy(mi => mi.Id).ToList().AsTask();
    public Task<List<Movie>> GetMovie(int id) => throw new NotSupportedException();
    public Task<List<Episode>> GetEpisode(int id) => throw new NotSupportedException();
    public Task<List<MusicVideo>> GetMusicVideo(int id) => throw new NotSupportedException();
    public Task<List<OtherVideo>> GetOtherVideo(int id) => throw new NotSupportedException();
    public Task<List<Song>> GetSong(int id) => throw new NotSupportedException();
    public Task<List<Image>> GetImage(int id) => throw new NotSupportedException();
    public Task<List<RemoteStream>> GetRemoteStream(int id) => throw new NotSupportedException();

    public Task<List<CollectionWithItems>> GetFakeCollections(
        int? collectionId,
        int? smartCollectionId,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<List<int>> PlayoutIdsUsingCollection(int collectionId) => throw new NotSupportedException();

    public Task<List<int>> PlayoutIdsUsingSmartCollection(int smartCollectionId) =>
        throw new NotSupportedException();
    public Task<bool> IsCustomPlaybackOrder(int collectionId) => false.AsTask();
    public Task<Option<string>> GetNameFromKey(CollectionKey emptyCollection, CancellationToken cancellationToken) => Option<string>.None.AsTask();

    public List<CollectionWithItems> GroupIntoFakeCollections(List<MediaItem> items, string fakeKey = null)
    {
        return [new CollectionWithItems(1, 0, fakeKey, items, true, PlaybackOrder.Shuffle, false)];
    }

    public Task<Option<Collection>> GetCollectionForCards(int id, CancellationToken cancellationToken) =>
        Option<Collection>.None.AsTask();

    public Task<List<Collection>> GetAllCollections(CancellationToken cancellationToken) =>
        new List<Collection>().AsTask();

    public Task<List<Playlist>> GetAllPlaylists(CancellationToken cancellationToken) =>
        new List<Playlist>().AsTask();

    public Task<List<SmartCollection>> GetAllSmartCollections(CancellationToken cancellationToken) =>
        new List<SmartCollection>().AsTask();

    public Task<Option<Collection>> GetCollectionById(int id, CancellationToken cancellationToken) =>
        Option<Collection>.None.AsTask();

    public Task<(int Count, List<CollectionPageRow> Items)> GetPagedCollections(
        string query,
        int pageNum,
        int pageSize,
        CancellationToken cancellationToken) =>
        Task.FromResult((0, new List<CollectionPageRow>()));

    public Task<(int Count, List<ExternalCollection> Items)> GetPagedExternalCollections(
        string query,
        int pageNum,
        int pageSize,
        CancellationToken cancellationToken) =>
        Task.FromResult((0, new List<ExternalCollection>()));

    public Task<(int Count, List<SmartCollection> Items)> GetPagedSmartCollections(
        string query,
        int pageNum,
        int pageSize,
        CancellationToken cancellationToken) =>
        Task.FromResult((0, new List<SmartCollection>()));

    public Task<Option<Playlist>> GetPlaylistById(int id, CancellationToken cancellationToken) =>
        Option<Playlist>.None.AsTask();

    public Task<List<PlaylistItem>> GetPlaylistItemsForEdit(int playlistId, CancellationToken cancellationToken) =>
        new List<PlaylistItem>().AsTask();

    public Task<Option<SmartCollection>> GetSmartCollectionById(int id, CancellationToken cancellationToken) =>
        Option<SmartCollection>.None.AsTask();

    public Task<Either<BaseError, bool>> AddItemToCollection<TMediaItem>(
        int collectionId,
        int mediaItemId,
        string notFoundError,
        CancellationToken cancellationToken) where TMediaItem : MediaItem =>
        Task.FromResult<Either<BaseError, bool>>(false);

    public Task<Either<BaseError, List<int>>> AddItemsToCollection(
        int collectionId,
        List<int> mediaItemIds,
        CancellationToken cancellationToken) =>
        Task.FromResult<Either<BaseError, List<int>>>(new List<int>());

    public Task<Either<BaseError, Unit>> AddItemToPlaylist<TMediaItem>(
        int playlistId,
        int mediaItemId,
        CollectionType collectionType,
        string notFoundError,
        CancellationToken cancellationToken) where TMediaItem : MediaItem =>
        Task.FromResult<Either<BaseError, Unit>>(Unit.Default);

    public Task<Either<BaseError, Unit>> AddItemsToPlaylist(
        int playlistId,
        Dictionary<CollectionType, List<int>> itemsByType,
        CancellationToken cancellationToken) =>
        Task.FromResult<Either<BaseError, Unit>>(Unit.Default);

    public Task<Either<BaseError, List<int>>> RemoveItemsFromCollection(
        int collectionId,
        List<int> mediaItemIds,
        CancellationToken cancellationToken) =>
        Task.FromResult<Either<BaseError, List<int>>>(new List<int>());

    public Task<Either<BaseError, bool>> ReorderCollectionItems(
        int collectionId,
        List<(int MediaItemId, int OrderIndex)> items,
        CancellationToken cancellationToken) =>
        Task.FromResult<Either<BaseError, bool>>(false);

    public Task<Either<BaseError, bool>> UpdateCollectionCustomOrder(
        int collectionId,
        List<(int MediaItemId, int CustomIndex)> orders,
        CancellationToken cancellationToken) =>
        Task.FromResult<Either<BaseError, bool>>(false);

    public Task<Either<BaseError, Collection>> CreateCollection(string name, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<Either<BaseError, bool>> UpdateCollection(
        int collectionId,
        string name,
        Option<bool> useCustomPlaybackOrder,
        CancellationToken cancellationToken) =>
        Task.FromResult<Either<BaseError, bool>>(false);

    public Task<Either<BaseError, List<int>>> DeleteCollection(int collectionId, CancellationToken cancellationToken) =>
        Task.FromResult<Either<BaseError, List<int>>>(new List<int>());

    public Task<Either<BaseError, Playlist>> CreatePlaylist(string name, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<Either<BaseError, Playlist>> UpdatePlaylist(
        int playlistId,
        string name,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<Option<BaseError>> DeletePlaylist(int playlistId, CancellationToken cancellationToken) =>
        Option<BaseError>.None.AsTask();

    public Task<Either<BaseError, List<PlaylistItem>>> ReplacePlaylistItems(
        int playlistId,
        string name,
        List<PlaylistItem> items,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<Either<BaseError, SmartCollection>> CreateSmartCollection(
        string name,
        string query,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<Either<BaseError, bool>> UpdateSmartCollection(
        int id,
        string name,
        string query,
        CancellationToken cancellationToken) =>
        Task.FromResult<Either<BaseError, bool>>(false);

    public Task<Either<BaseError, Unit>> DeleteSmartCollection(int id, CancellationToken cancellationToken) =>
        Task.FromResult<Either<BaseError, Unit>>(Unit.Default);

    public Task<Option<MediaItem>> GetMediaItemForPreview(int mediaItemId, CancellationToken cancellationToken) =>
        Option<MediaItem>.None.AsTask();

    public Task<bool> CollectionOrExternalNameExists(string name, CancellationToken cancellationToken) =>
        false.AsTask();

    public Task<bool> TraktExternalCollectionExists(string externalId, CancellationToken cancellationToken) =>
        false.AsTask();

    public Task<ExternalCollection> CreateExternalCollection(
        string name,
        string description,
        ExternalCollectionProvider provider,
        string externalId,
        string url,
        bool autoSync,
        int syncFrequencyHours,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<Either<BaseError, Unit>> DeleteExternalCollection(
        int externalCollectionId,
        CancellationToken cancellationToken) =>
        Task.FromResult<Either<BaseError, Unit>>(Unit.Default);

    public Task<List<int>> GetAllExternalCollectionIds(CancellationToken cancellationToken) =>
        new List<int>().AsTask();

    public Task<List<ExternalCollection>> GetAutoSyncExternalCollections(CancellationToken cancellationToken) =>
        new List<ExternalCollection>().AsTask();

    public Task<Option<ExternalCollection>> GetExternalCollectionById(int id, CancellationToken cancellationToken) =>
        Option<ExternalCollection>.None.AsTask();

    public Task RecordExternalCollectionSyncFailure(int id, string error, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public Task RecordTraktSyncFailure(string externalId, string error, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public Task<ExternalCollection> SyncTraktExternalCollection(
        string externalId,
        string url,
        string name,
        string description,
        int syncFrequencyHours,
        bool autoSync,
        List<(int MediaItemId, int Rank)> items,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<Option<int>> IdentifyTraktMovie(
        List<string> guids,
        string title,
        int? year,
        CancellationToken cancellationToken) =>
        Option<int>.None.AsTask();

    public Task<Option<int>> IdentifyTraktShow(
        List<string> guids,
        string title,
        int? year,
        CancellationToken cancellationToken) =>
        Option<int>.None.AsTask();

    public Task<Option<int>> IdentifyTraktSeason(
        List<string> guids,
        string title,
        int? season,
        CancellationToken cancellationToken) =>
        Option<int>.None.AsTask();

    public Task<Option<int>> IdentifyTraktEpisode(
        List<string> guids,
        string title,
        int? season,
        int? episode,
        CancellationToken cancellationToken) =>
        Option<int>.None.AsTask();
}
