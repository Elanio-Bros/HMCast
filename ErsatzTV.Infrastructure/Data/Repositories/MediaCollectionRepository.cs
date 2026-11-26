using System.Diagnostics.CodeAnalysis;
using Dapper;
using ErsatzTV.Core;
using ErsatzTV.Core.Comparison;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Extensions;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Search;
using ErsatzTV.Core.Scheduling;
using ErsatzTV.Core.Search;
using ErsatzTV.Infrastructure.Extensions;
using ErsatzTV.Infrastructure.Search;
using Microsoft.EntityFrameworkCore;

namespace ErsatzTV.Infrastructure.Data.Repositories;

public class MediaCollectionRepository : IMediaCollectionRepository
{
    private readonly IDbContextFactory<TvContext> _dbContextFactory;
    private readonly ISearchIndex _searchIndex;

    public MediaCollectionRepository(
        ISearchIndex searchIndex,
        IDbContextFactory<TvContext> dbContextFactory)
    {
        _searchIndex = searchIndex;
        _dbContextFactory = dbContextFactory;
    }

    public async Task<Dictionary<PlaylistItem, List<MediaItem>>> GetPlaylistItemMap(
        int playlistId,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var result = new Dictionary<PlaylistItem, List<MediaItem>>();

        Option<Playlist> maybePlaylist = await dbContext.Playlists
            .AsNoTracking()
            .Include(p => p.Items)
                .ThenInclude(i => i.Commercials)
                    .ThenInclude(c => c.CommercialPreset)
                        .ThenInclude(cp => cp.Collection)
            .Include(p => p.Items)
                .ThenInclude(i => i.Commercials)
                    .ThenInclude(c => c.CommercialPreset)
                        .ThenInclude(cp => cp.MediaItem)
            .SelectOneAsync(p => p.Id, p => p.Id == playlistId, cancellationToken);

        foreach (PlaylistItem playlistItem in maybePlaylist.SelectMany(p => p.Items))
        {
            var mediaItems = new List<MediaItem>();

            switch (playlistItem.CollectionType)
            {
                case CollectionType.Collection:
                    foreach (int collectionId in Optional(playlistItem.CollectionId))
                    {
                        mediaItems.AddRange(await GetMovieItems(dbContext, collectionId));
                        mediaItems.AddRange(await GetShowItems(dbContext, collectionId));
                        mediaItems.AddRange(await GetSeasonItems(dbContext, collectionId));
                        mediaItems.AddRange(await GetEpisodeItems(dbContext, collectionId));
                        mediaItems.AddRange(await GetArtistItems(dbContext, collectionId));
                        mediaItems.AddRange(await GetMusicVideoItems(dbContext, collectionId));
                        mediaItems.AddRange(await GetOtherVideoItems(dbContext, collectionId));
                        mediaItems.AddRange(await GetSongItems(dbContext, collectionId));
                        mediaItems.AddRange(await GetImageItems(dbContext, collectionId));
                        mediaItems.AddRange(await GetRemoteStreamItems(dbContext, collectionId));
                    }

                    break;

                case CollectionType.TelevisionShow:
                    foreach (int mediaItemId in Optional(playlistItem.MediaItemId))
                    {
                        mediaItems.AddRange(await GetShowItemsFromShowId(dbContext, mediaItemId));
                    }

                    break;

                case CollectionType.TelevisionSeason:
                    foreach (int mediaItemId in Optional(playlistItem.MediaItemId))
                    {
                        mediaItems.AddRange(await GetSeasonItemsFromSeasonId(dbContext, mediaItemId));
                    }

                    break;

                case CollectionType.Artist:
                    foreach (int mediaItemId in Optional(playlistItem.MediaItemId))
                    {
                        mediaItems.AddRange(await GetArtistItemsFromArtistId(dbContext, mediaItemId));
                    }

                    break;


                case CollectionType.SmartCollection:
                    foreach (int smartCollectionId in Optional(playlistItem.SmartCollectionId))
                    {
                        mediaItems.AddRange(await GetSmartCollectionItems(smartCollectionId, cancellationToken));
                    }

                    break;

                case CollectionType.Movie:
                    foreach (int mediaItemId in Optional(playlistItem.MediaItemId))
                    {
                        mediaItems.AddRange(await GetMovieItems(dbContext, [mediaItemId]));
                    }

                    break;

                case CollectionType.Episode:
                    foreach (int mediaItemId in Optional(playlistItem.MediaItemId))
                    {
                        mediaItems.AddRange(await GetEpisodeItems(dbContext, [mediaItemId]));
                    }

                    break;

                case CollectionType.MusicVideo:
                    foreach (int mediaItemId in Optional(playlistItem.MediaItemId))
                    {
                        mediaItems.AddRange(await GetMusicVideoItems(dbContext, [mediaItemId]));
                    }

                    break;

                case CollectionType.OtherVideo:
                    foreach (int mediaItemId in Optional(playlistItem.MediaItemId))
                    {
                        mediaItems.AddRange(await GetOtherVideoItems(dbContext, [mediaItemId]));
                    }

                    break;

                case CollectionType.Song:
                    foreach (int mediaItemId in Optional(playlistItem.MediaItemId))
                    {
                        mediaItems.AddRange(await GetSongItems(dbContext, [mediaItemId]));
                    }

                    break;

                case CollectionType.Image:
                    foreach (int mediaItemId in Optional(playlistItem.MediaItemId))
                    {
                        mediaItems.AddRange(await GetImageItems(dbContext, [mediaItemId]));
                    }

                    break;

                case CollectionType.RemoteStream:
                    foreach (int mediaItemId in Optional(playlistItem.MediaItemId))
                    {
                        mediaItems.AddRange(await GetRemoteStreamItems(dbContext, [mediaItemId]));
                    }

                    break;
            }

            result.Add(playlistItem, mediaItems);
        }

        return result;
    }

    public async Task<Dictionary<PlaylistItem, List<MediaItem>>> GetPlaylistItemMap(
        string name,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        Option<Playlist> maybePlaylist = await dbContext.Playlists
            .AsNoTracking()
            .SingleOrDefaultAsync(p => p.Name == name, cancellationToken);

        foreach (Playlist playlist in maybePlaylist)
        {
            return await GetPlaylistItemMap(playlist.Id, cancellationToken);
        }

        return [];
    }

    public async Task<Dictionary<PlaylistItem, List<MediaItem>>> GetPlaylistItemMap(
        Playlist playlist,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var result = new Dictionary<PlaylistItem, List<MediaItem>>();

        foreach (PlaylistItem playlistItem in playlist.Items)
        {
            var mediaItems = new List<MediaItem>();

            switch (playlistItem.CollectionType)
            {
                case CollectionType.Collection:
                    foreach (int collectionId in Optional(playlistItem.CollectionId))
                    {
                        mediaItems.AddRange(await GetMovieItems(dbContext, collectionId));
                        mediaItems.AddRange(await GetShowItems(dbContext, collectionId));
                        mediaItems.AddRange(await GetSeasonItems(dbContext, collectionId));
                        mediaItems.AddRange(await GetEpisodeItems(dbContext, collectionId));
                        mediaItems.AddRange(await GetArtistItems(dbContext, collectionId));
                        mediaItems.AddRange(await GetMusicVideoItems(dbContext, collectionId));
                        mediaItems.AddRange(await GetOtherVideoItems(dbContext, collectionId));
                        mediaItems.AddRange(await GetSongItems(dbContext, collectionId));
                        mediaItems.AddRange(await GetImageItems(dbContext, collectionId));
                        mediaItems.AddRange(await GetRemoteStreamItems(dbContext, collectionId));
                    }

                    break;

                case CollectionType.TelevisionShow:
                    foreach (int mediaItemId in Optional(playlistItem.MediaItemId))
                    {
                        mediaItems.AddRange(await GetShowItemsFromShowId(dbContext, mediaItemId));
                    }

                    break;

                case CollectionType.TelevisionSeason:
                    foreach (int mediaItemId in Optional(playlistItem.MediaItemId))
                    {
                        mediaItems.AddRange(await GetSeasonItemsFromSeasonId(dbContext, mediaItemId));
                    }

                    break;

                case CollectionType.Artist:
                    foreach (int mediaItemId in Optional(playlistItem.MediaItemId))
                    {
                        mediaItems.AddRange(await GetArtistItemsFromArtistId(dbContext, mediaItemId));
                    }

                    break;


                case CollectionType.SmartCollection:
                    foreach (int smartCollectionId in Optional(playlistItem.SmartCollectionId))
                    {
                        mediaItems.AddRange(await GetSmartCollectionItems(smartCollectionId, cancellationToken));
                    }

                    break;

                case CollectionType.Movie:
                    foreach (int mediaItemId in Optional(playlistItem.MediaItemId))
                    {
                        mediaItems.AddRange(await GetMovieItems(dbContext, [mediaItemId]));
                    }

                    break;

                case CollectionType.Episode:
                    foreach (int mediaItemId in Optional(playlistItem.MediaItemId))
                    {
                        mediaItems.AddRange(await GetEpisodeItems(dbContext, [mediaItemId]));
                    }

                    break;

                case CollectionType.MusicVideo:
                    foreach (int mediaItemId in Optional(playlistItem.MediaItemId))
                    {
                        mediaItems.AddRange(await GetMusicVideoItems(dbContext, [mediaItemId]));
                    }

                    break;

                case CollectionType.OtherVideo:
                    foreach (int mediaItemId in Optional(playlistItem.MediaItemId))
                    {
                        mediaItems.AddRange(await GetOtherVideoItems(dbContext, [mediaItemId]));
                    }

                    break;

                case CollectionType.Song:
                    foreach (int mediaItemId in Optional(playlistItem.MediaItemId))
                    {
                        mediaItems.AddRange(await GetSongItems(dbContext, [mediaItemId]));
                    }

                    break;

                case CollectionType.Image:
                    foreach (int mediaItemId in Optional(playlistItem.MediaItemId))
                    {
                        mediaItems.AddRange(await GetImageItems(dbContext, [mediaItemId]));
                    }

                    break;

                case CollectionType.RemoteStream:
                    foreach (int mediaItemId in Optional(playlistItem.MediaItemId))
                    {
                        mediaItems.AddRange(await GetRemoteStreamItems(dbContext, [mediaItemId]));
                    }

                    break;
            }

            result.Add(playlistItem, mediaItems);
        }

        return result;
    }

    public async Task<Option<Collection>> GetCollectionWithCollectionItemsUntracked(int id)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync();
        return await dbContext.Collections
            .AsNoTracking()
            .Include(c => c.CollectionItems)
            .OrderBy(c => c.Id)
            .SingleOrDefaultAsync(c => c.Id == id)
            .Map(Optional);
    }

    public async Task<List<MediaItem>> GetItems(int id)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync();

        var result = new List<MediaItem>();

        result.AddRange(await GetMovieItems(dbContext, id));
        result.AddRange(await GetShowItems(dbContext, id));
        result.AddRange(await GetSeasonItems(dbContext, id));
        result.AddRange(await GetEpisodeItems(dbContext, id));
        result.AddRange(await GetArtistItems(dbContext, id));
        result.AddRange(await GetMusicVideoItems(dbContext, id));
        result.AddRange(await GetOtherVideoItems(dbContext, id));
        result.AddRange(await GetSongItems(dbContext, id));
        result.AddRange(await GetImageItems(dbContext, id));
        result.AddRange(await GetRemoteStreamItems(dbContext, id));

        var collectionItems = await dbContext.CollectionItems
            .AsNoTracking()
            .Where(ci => ci.CollectionId == id)
            .ToListAsync();

        if (collectionItems.Count == 0)
        {
            return result.Distinct().ToList();
        }

        var orderMap = collectionItems.ToDictionary(ci => ci.MediaItemId, ci => ci.OrderIndex);

        int GetItemOrder(MediaItem item)
        {
            if (orderMap.TryGetValue(item.Id, out int order))
            {
                return order;
            }

            if (item is Episode ep)
            {
                if (orderMap.TryGetValue(ep.SeasonId, out int seasonOrder))
                {
                    return seasonOrder;
                }

                if (ep.Season?.ShowId != null && orderMap.TryGetValue(ep.Season.ShowId, out int showOrder))
                {
                    return showOrder;
                }
            }
            else if (item is MusicVideo mv && orderMap.TryGetValue(mv.ArtistId, out int artistOrder))
            {
                return artistOrder;
            }

            return int.MaxValue;
        }

        return result.Distinct().OrderBy(GetItemOrder).ToList();
    }

    public async Task<List<MediaItem>> GetItemsFromLibrary(int libraryId)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync();

        var result = new List<MediaItem>();

        IEnumerable<int> movieIds = await dbContext.Connection.QueryAsync<int>(
            @"SELECT m.Id FROM Movie m
            INNER JOIN MediaItem mi ON mi.Id = m.Id
            INNER JOIN LibraryPath lp ON lp.Id = mi.LibraryPathId
            WHERE lp.LibraryId = @LibraryId",
            new { LibraryId = libraryId });
        result.AddRange(await GetMovieItems(dbContext, movieIds));

        IEnumerable<int> episodeIds = await dbContext.Connection.QueryAsync<int>(
            @"SELECT e.Id FROM Episode e
            INNER JOIN MediaItem mi ON mi.Id = e.Id
            INNER JOIN LibraryPath lp ON lp.Id = mi.LibraryPathId
            WHERE lp.LibraryId = @LibraryId",
            new { LibraryId = libraryId });
        result.AddRange(await GetEpisodeItems(dbContext, episodeIds));

        IEnumerable<int> musicVideoIds = await dbContext.Connection.QueryAsync<int>(
            @"SELECT mv.Id FROM MusicVideo mv
            INNER JOIN MediaItem mi ON mi.Id = mv.Id
            INNER JOIN LibraryPath lp ON lp.Id = mi.LibraryPathId
            WHERE lp.LibraryId = @LibraryId",
            new { LibraryId = libraryId });
        result.AddRange(await GetMusicVideoItems(dbContext, musicVideoIds));

        IEnumerable<int> otherVideoIds = await dbContext.Connection.QueryAsync<int>(
            @"SELECT ov.Id FROM OtherVideo ov
            INNER JOIN MediaItem mi ON mi.Id = ov.Id
            INNER JOIN LibraryPath lp ON lp.Id = mi.LibraryPathId
            WHERE lp.LibraryId = @LibraryId",
            new { LibraryId = libraryId });
        result.AddRange(await GetOtherVideoItems(dbContext, otherVideoIds));

        IEnumerable<int> songIds = await dbContext.Connection.QueryAsync<int>(
            @"SELECT s.Id FROM Song s
            INNER JOIN MediaItem mi ON mi.Id = s.Id
            INNER JOIN LibraryPath lp ON lp.Id = mi.LibraryPathId
            WHERE lp.LibraryId = @LibraryId",
            new { LibraryId = libraryId });
        result.AddRange(await GetSongItems(dbContext, songIds));

        IEnumerable<int> imageIds = await dbContext.Connection.QueryAsync<int>(
            @"SELECT i.Id FROM Image i
            INNER JOIN MediaItem mi ON mi.Id = i.Id
            INNER JOIN LibraryPath lp ON lp.Id = mi.LibraryPathId
            WHERE lp.LibraryId = @LibraryId",
            new { LibraryId = libraryId });
        result.AddRange(await GetImageItems(dbContext, imageIds));

        return result.Distinct()
            .OrderBy(item => item.GetPath().Replace('\\', '/'), NaturalStringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<List<MediaItem>> GetItemsFromFolder(int libraryId, string folder)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync();

        List<string> libraryRoots = await dbContext.LibraryPaths
            .AsNoTracking()
            .Where(lp => lp.LibraryId == libraryId)
            .Select(lp => lp.Path)
            .ToListAsync();

        List<MediaItem> allItems = await GetItemsFromLibrary(libraryId);

        if (string.IsNullOrWhiteSpace(folder))
        {
            return allItems;
        }

        string normalizedFolder = folder.Replace('\\', '/').Trim('/');

        var filtered = new List<MediaItem>();
        foreach (MediaItem item in allItems)
        {
            string rawPath = item.GetPath();
            if (string.IsNullOrWhiteSpace(rawPath))
            {
                continue;
            }

            string normalizedPath = rawPath.Replace('\\', '/').Trim('/');

            string relativePath = normalizedPath;
            foreach (string root in libraryRoots)
            {
                if (string.IsNullOrWhiteSpace(root))
                {
                    continue;
                }

                string normalizedRoot = root.Replace('\\', '/').Trim('/');
                if (normalizedPath.StartsWith(normalizedRoot + "/", StringComparison.OrdinalIgnoreCase))
                {
                    relativePath = normalizedPath.Substring(normalizedRoot.Length + 1);
                    break;
                }
            }

            if (relativePath.Equals(normalizedFolder, StringComparison.OrdinalIgnoreCase) ||
                relativePath.StartsWith(normalizedFolder + "/", StringComparison.OrdinalIgnoreCase) ||
                normalizedPath.Equals(normalizedFolder, StringComparison.OrdinalIgnoreCase) ||
                normalizedPath.StartsWith(normalizedFolder + "/", StringComparison.OrdinalIgnoreCase))
            {
                filtered.Add(item);
            }
        }

        return filtered
            .OrderBy(item => item.GetPath().Replace('\\', '/'), NaturalStringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<List<MediaItem>> GetCollectionItemsByName(string name, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        Option<Collection> maybeCollection = await dbContext.Collections
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.Name == name, cancellationToken);

        foreach (Collection collection in maybeCollection)
        {
            return await GetItems(collection.Id);
        }

        return [];
    }


    public async Task<List<MediaItem>> GetSmartCollectionItems(int id, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        Option<SmartCollection> maybeCollection = await dbContext.SmartCollections
            .AsNoTracking()
            .SelectOneAsync(sc => sc.Id, sc => sc.Id == id, cancellationToken);

        foreach (SmartCollection collection in maybeCollection)
        {
            return await GetSmartCollectionItems(collection.Query, collection.Name, cancellationToken);
        }

        return [];
    }

    public async Task<List<MediaItem>> GetSmartCollectionItemsByName(string name, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        Option<SmartCollection> maybeCollection = await dbContext.SmartCollections
            .AsNoTracking()
            .SingleOrDefaultAsync(sc => sc.Name == name, cancellationToken);

        foreach (SmartCollection collection in maybeCollection)
        {
            return await GetSmartCollectionItems(collection.Query, collection.Name, cancellationToken);
        }

        return [];
    }

    public async Task<List<MediaItem>> GetSmartCollectionItems(
        string query,
        string smartCollectionName,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var result = new List<MediaItem>();

        // elasticsearch doesn't like when we ask for a limit of zero, so use 10,000
        SearchResult searchResults = await _searchIndex.Search(
            query,
            smartCollectionName,
            0,
            10_000,
            cancellationToken);

        var movieIds = searchResults.Items
            .Filter(i => i.Type == LuceneSearchIndex.MovieType)
            .Map(i => i.Id)
            .ToList();
        result.AddRange(await GetMovieItems(dbContext, movieIds));

        foreach (int showId in searchResults.Items.Filter(i => i.Type == LuceneSearchIndex.ShowType).Map(i => i.Id))
        {
            result.AddRange(await GetShowItemsFromShowId(dbContext, showId));
        }

        foreach (int seasonId in searchResults.Items.Filter(i => i.Type == LuceneSearchIndex.SeasonType)
                     .Map(i => i.Id))
        {
            result.AddRange(await GetSeasonItemsFromSeasonId(dbContext, seasonId));
        }

        foreach (int artistId in searchResults.Items.Filter(i => i.Type == LuceneSearchIndex.ArtistType)
                     .Map(i => i.Id))
        {
            result.AddRange(await GetArtistItemsFromArtistId(dbContext, artistId));
        }

        var musicVideoIds = searchResults.Items
            .Filter(i => i.Type == LuceneSearchIndex.MusicVideoType)
            .Map(i => i.Id)
            .ToList();
        result.AddRange(await GetMusicVideoItems(dbContext, musicVideoIds));

        var episodeIds = searchResults.Items
            .Filter(i => i.Type == LuceneSearchIndex.EpisodeType)
            .Map(i => i.Id)
            .ToList();
        result.AddRange(await GetEpisodeItems(dbContext, episodeIds));

        var otherVideoIds = searchResults.Items
            .Filter(i => i.Type == LuceneSearchIndex.OtherVideoType)
            .Map(i => i.Id)
            .ToList();
        result.AddRange(await GetOtherVideoItems(dbContext, otherVideoIds));

        var songIds = searchResults.Items
            .Filter(i => i.Type == LuceneSearchIndex.SongType)
            .Map(i => i.Id)
            .ToList();
        result.AddRange(await GetSongItems(dbContext, songIds));

        var imageIds = searchResults.Items
            .Filter(i => i.Type == LuceneSearchIndex.ImageType)
            .Map(i => i.Id)
            .ToList();
        result.AddRange(await GetImageItems(dbContext, imageIds));

        var remoteStreamIds = searchResults.Items
            .Filter(i => i.Type == LuceneSearchIndex.RemoteStreamType)
            .Map(i => i.Id)
            .ToList();
        result.AddRange(await GetRemoteStreamItems(dbContext, remoteStreamIds));

        return result.DistinctBy(x => x.Id).ToList();
    }

    public async Task<List<MediaItem>> GetShowItemsByShowGuids(List<string> guids)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync();

        var result = new List<MediaItem>();

        System.Collections.Generic.HashSet<int> showIds = [];

        foreach (string guid in guids)
        {
            // don't search any more once we have a matching show
            if (showIds.Count > 0)
            {
                break;
            }

            List<int> nextIds = await dbContext.ShowMetadata
                .AsNoTracking()
                .Filter(sm => sm.Guids.Any(g => g.Guid == guid))
                .Map(sm => sm.ShowId)
                .ToListAsync();

            foreach (int showId in nextIds)
            {
                showIds.Add(showId);
            }
        }

        // multiple shows are not supported here, just use the first match
        foreach (int showId in showIds.HeadOrNone())
        {
            result.AddRange(await GetShowItemsFromShowId(dbContext, showId));
        }

        return result;
    }


    public async Task<List<MediaItem>> GetPlaylistItems(int id, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var result = new List<MediaItem>();

        Option<Playlist> maybePlaylist = await dbContext.Playlists
            .AsNoTracking()
            .Include(p => p.Items)
            .SelectOneAsync(p => p.Id, p => p.Id == id, cancellationToken);

        foreach (PlaylistItem playlistItem in maybePlaylist.SelectMany(p => p.Items))
        {
            switch (playlistItem.CollectionType)
            {
                case CollectionType.Collection:
                    foreach (int collectionId in Optional(playlistItem.CollectionId))
                    {
                        result.AddRange(await GetMovieItems(dbContext, collectionId));
                        result.AddRange(await GetShowItems(dbContext, collectionId));
                        result.AddRange(await GetSeasonItems(dbContext, collectionId));
                        result.AddRange(await GetEpisodeItems(dbContext, collectionId));
                        result.AddRange(await GetArtistItems(dbContext, collectionId));
                        result.AddRange(await GetMusicVideoItems(dbContext, collectionId));
                        result.AddRange(await GetOtherVideoItems(dbContext, collectionId));
                        result.AddRange(await GetSongItems(dbContext, collectionId));
                        result.AddRange(await GetImageItems(dbContext, collectionId));
                        result.AddRange(await GetRemoteStreamItems(dbContext, collectionId));
                    }

                    break;

                case CollectionType.TelevisionShow:
                    foreach (int mediaItemId in Optional(playlistItem.MediaItemId))
                    {
                        result.AddRange(await GetShowItemsFromShowId(dbContext, mediaItemId));
                    }

                    break;

                case CollectionType.TelevisionSeason:
                    foreach (int mediaItemId in Optional(playlistItem.MediaItemId))
                    {
                        result.AddRange(await GetSeasonItemsFromSeasonId(dbContext, mediaItemId));
                    }

                    break;

                case CollectionType.Artist:
                    foreach (int mediaItemId in Optional(playlistItem.MediaItemId))
                    {
                        result.AddRange(await GetArtistItemsFromArtistId(dbContext, mediaItemId));
                    }

                    break;


                case CollectionType.SmartCollection:
                    foreach (int smartCollectionId in Optional(playlistItem.SmartCollectionId))
                    {
                        result.AddRange(await GetSmartCollectionItems(smartCollectionId, cancellationToken));
                    }

                    break;

                case CollectionType.Movie:
                    foreach (int mediaItemId in Optional(playlistItem.MediaItemId))
                    {
                        result.AddRange(await GetMovieItems(dbContext, [mediaItemId]));
                    }

                    break;

                case CollectionType.Episode:
                    foreach (int mediaItemId in Optional(playlistItem.MediaItemId))
                    {
                        result.AddRange(await GetEpisodeItems(dbContext, [mediaItemId]));
                    }

                    break;

                case CollectionType.MusicVideo:
                    foreach (int mediaItemId in Optional(playlistItem.MediaItemId))
                    {
                        result.AddRange(await GetMusicVideoItems(dbContext, [mediaItemId]));
                    }

                    break;

                case CollectionType.OtherVideo:
                    foreach (int mediaItemId in Optional(playlistItem.MediaItemId))
                    {
                        result.AddRange(await GetOtherVideoItems(dbContext, [mediaItemId]));
                    }

                    break;

                case CollectionType.Song:
                    foreach (int mediaItemId in Optional(playlistItem.MediaItemId))
                    {
                        result.AddRange(await GetSongItems(dbContext, [mediaItemId]));
                    }

                    break;

                case CollectionType.Image:
                    foreach (int mediaItemId in Optional(playlistItem.MediaItemId))
                    {
                        result.AddRange(await GetImageItems(dbContext, [mediaItemId]));
                    }

                    break;

                case CollectionType.RemoteStream:
                    foreach (int mediaItemId in Optional(playlistItem.MediaItemId))
                    {
                        result.AddRange(await GetRemoteStreamItems(dbContext, [mediaItemId]));
                    }

                    break;
            }
        }

        return result.DistinctBy(x => x.Id).ToList();
    }

    public async Task<List<Movie>> GetMovie(int id)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync();
        return await GetMovieItems(dbContext, [id]);
    }

    public async Task<List<Episode>> GetEpisode(int id)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync();
        return await GetEpisodeItems(dbContext, [id]);
    }

    public async Task<List<MusicVideo>> GetMusicVideo(int id)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync();
        return await GetMusicVideoItems(dbContext, [id]);
    }

    public async Task<List<OtherVideo>> GetOtherVideo(int id)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync();
        return await GetOtherVideoItems(dbContext, [id]);
    }

    public async Task<List<Song>> GetSong(int id)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync();
        return await GetSongItems(dbContext, [id]);
    }

    public async Task<List<Image>> GetImage(int id)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync();
        return await GetImageItems(dbContext, [id]);
    }

    public async Task<List<RemoteStream>> GetRemoteStream(int id)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync();
        return await GetRemoteStreamItems(dbContext, [id]);
    }

    public async Task<List<CollectionWithItems>> GetFakeCollections(
        int? collectionId,
        int? smartCollectionId,
        CancellationToken cancellationToken)
    {
        var items = new List<MediaItem>();

        if (collectionId.HasValue)
        {
            items = await GetItems(collectionId.Value);
        }

        if (smartCollectionId.HasValue)
        {
            items = await GetSmartCollectionItems(smartCollectionId.Value, cancellationToken);
        }

        return GroupIntoFakeCollections(items);
    }

    public async Task<List<int>> PlayoutIdsUsingCollection(int collectionId)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync();
        return await dbContext.Connection.QueryAsync<int>(
                @"SELECT DISTINCT p.PlayoutId
                    FROM PlayoutProgramScheduleAnchor p
                    WHERE p.CollectionId = @CollectionId",
                new { CollectionId = collectionId })
            .Map(result => result.ToList());
    }


    public async Task<List<int>> PlayoutIdsUsingSmartCollection(int smartCollectionId)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync();
        return await dbContext.Connection.QueryAsync<int>(
                @"SELECT DISTINCT p.PlayoutId
                    FROM PlayoutProgramScheduleAnchor p
                    WHERE p.SmartCollectionId = @SmartCollectionId",
                new { SmartCollectionId = smartCollectionId })
            .Map(result => result.ToList());
    }

    public async Task<bool> IsCustomPlaybackOrder(int collectionId)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync();
        return await dbContext.Connection.QuerySingleAsync<bool>(
            @"SELECT IFNULL(MIN(UseCustomPlaybackOrder), 0) FROM Collection WHERE Id = @CollectionId",
            new { CollectionId = collectionId });
    }

    public async Task<Option<string>> GetNameFromKey(CollectionKey emptyCollection, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        return emptyCollection.CollectionType switch
        {
            CollectionType.Artist => await dbContext.Artists
                .AsNoTracking()
                .Include(a => a.ArtistMetadata)
                .SelectOneAsync(a => a.Id, a => a.Id == emptyCollection.MediaItemId.Value, cancellationToken)
                .MapT(a => a.ArtistMetadata.Head().Title),
            CollectionType.Collection => await dbContext.Collections
                .AsNoTracking()
                .SelectOneAsync(c => c.Id, c => c.Id == emptyCollection.CollectionId.Value, cancellationToken)
                .MapT(c => c.Name),
            CollectionType.SmartCollection => await dbContext.SmartCollections
                .AsNoTracking()
                .SelectOneAsync(c => c.Id, c => c.Id == emptyCollection.SmartCollectionId.Value, cancellationToken)
                .MapT(c => c.Name),
            CollectionType.TelevisionSeason => await dbContext.Seasons
                .AsNoTracking()
                .Include(s => s.SeasonMetadata)
                .Include(s => s.Show)
                .ThenInclude(s => s.ShowMetadata)
                .SelectOneAsync(a => a.Id, a => a.Id == emptyCollection.MediaItemId.Value, cancellationToken)
                .MapT(s => $"{s.Show.ShowMetadata.Head().Title} Season {s.SeasonNumber}"),
            CollectionType.TelevisionShow => await dbContext.Shows.Include(s => s.ShowMetadata)
                .AsNoTracking()
                .SelectOneAsync(a => a.Id, a => a.Id == emptyCollection.MediaItemId.Value, cancellationToken)
                .MapT(s => s.ShowMetadata.Head().Title),
            CollectionType.Playlist => await dbContext.Playlists
                .AsNoTracking()
                .SelectOneAsync(p => p.Id, p => p.Id == emptyCollection.PlaylistId.Value, cancellationToken)
                .MapT(p => p.Name),
            _ => None
        };
    }

    [SuppressMessage("Performance", "CA1822:Mark members as static")]
    public List<CollectionWithItems> GroupIntoFakeCollections(List<MediaItem> items, string fakeKey = null)
    {
        int id = -1;
        var result = new List<CollectionWithItems>();

        var showCollections = new Dictionary<int, List<MediaItem>>();
        foreach (Episode episode in items.OfType<Episode>())
        {
            List<MediaItem> list = showCollections.TryGetValue(episode.Season.ShowId, out List<MediaItem> collection)
                ? collection
                : new List<MediaItem>();

            if (list.All(i => i.Id != episode.Id))
            {
                list.Add(episode);
            }

            showCollections[episode.Season.ShowId] = list;
        }

        foreach ((int showId, List<MediaItem> list) in showCollections)
        {
            result.Add(
                new CollectionWithItems(
                    showId,
                    0,
                    fakeKey,
                    list,
                    true,
                    PlaybackOrder.Chronological,
                    false));
        }

        var artistCollections = new Dictionary<int, List<MediaItem>>();
        foreach (MusicVideo musicVideo in items.OfType<MusicVideo>())
        {
            List<MediaItem> list = artistCollections.TryGetValue(musicVideo.ArtistId, out List<MediaItem> collection)
                ? collection
                : new List<MediaItem>();

            if (list.All(i => i.Id != musicVideo.Id))
            {
                list.Add(musicVideo);
            }

            artistCollections[musicVideo.ArtistId] = list;
        }

        foreach ((int artistId, List<MediaItem> list) in artistCollections)
        {
            result.Add(
                new CollectionWithItems(
                    0,
                    artistId,
                    fakeKey,
                    list,
                    true,
                    PlaybackOrder.Chronological,
                    false));
        }

        var allArtists = items.OfType<Song>()
            .SelectMany(s => s.SongMetadata)
            .Map(sm => sm.AlbumArtists.HeadOrNone().Match(aa => aa, string.Empty))
            .Distinct()
            .ToList();

        if (!allArtists.Contains(string.Empty))
        {
            allArtists.Add(string.Empty);
        }

        var songArtistCollections = new Dictionary<int, List<MediaItem>>();
        foreach (Song song in items.OfType<Song>())
        {
            string firstArtist = song.SongMetadata
                .SelectMany(sm => sm.AlbumArtists)
                .HeadOrNone()
                .Match(aa => aa, string.Empty);

            int key = allArtists.IndexOf(firstArtist);

            List<MediaItem> list = songArtistCollections.TryGetValue(key, out List<MediaItem> collection)
                ? collection
                : [];

            if (list.All(i => i.Id != song.Id))
            {
                list.Add(song);
            }

            songArtistCollections[key] = list;
        }

        foreach ((int index, List<MediaItem> list) in songArtistCollections)
        {
            result.Add(
                new CollectionWithItems(
                    id,
                    id,
                    $"{fakeKey}:artist:{allArtists[index]}",
                    list,
                    true,
                    PlaybackOrder.Chronological,
                    false));

            id--;
        }

        result.Add(
            new CollectionWithItems(
                id,
                id,
                fakeKey,
                items.OfType<Movie>().Cast<MediaItem>().ToList(),
                true,
                PlaybackOrder.Chronological,
                false));
        id--;

        result.Add(
            new CollectionWithItems(
                id,
                id,
                fakeKey,
                items.OfType<OtherVideo>().Cast<MediaItem>().ToList(),
                true,
                PlaybackOrder.Chronological,
                false));

        return result.Filter(c => c.MediaItems.Count != 0).ToList();
    }

    private static async Task<List<Movie>> GetMovieItems(TvContext dbContext, int collectionId)
    {
        IEnumerable<int> ids = await dbContext.Connection.QueryAsync<int>(
            @"SELECT m.Id FROM CollectionItem ci
            INNER JOIN Movie m ON m.Id = ci.MediaItemId
            WHERE ci.CollectionId = @CollectionId",
            new { CollectionId = collectionId });

        return await GetMovieItems(dbContext, ids);
    }

    private static Task<List<Movie>> GetMovieItems(TvContext dbContext, IEnumerable<int> movieIds) =>
        dbContext.Movies
            .TagWithCallSite()
            .AsNoTracking()
            .Include(m => m.LibraryPath)
            .ThenInclude(lp => lp.Library)
            .Include(m => m.MovieMetadata)
            .ThenInclude(mm => mm.Subtitles)
            .Include(m => m.MovieMetadata)
            .ThenInclude(mm => mm.Directors)
            .Include(m => m.MediaVersions)
            .ThenInclude(mv => mv.Chapters)
            .Include(m => m.MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(m => m.MediaVersions)
            .ThenInclude(mv => mv.Streams)
            .Filter(m => movieIds.Contains(m.Id))
            .ToListAsync();

    private static async Task<List<MusicVideo>> GetArtistItems(TvContext dbContext, int collectionId)
    {
        IEnumerable<int> ids = await dbContext.Connection.QueryAsync<int>(
            @"SELECT MusicVideo.Id FROM CollectionItem ci
            INNER JOIN Artist on Artist.Id = ci.MediaItemId
            INNER JOIN MusicVideo on Artist.Id = MusicVideo.ArtistId
            WHERE ci.CollectionId = @CollectionId",
            new { CollectionId = collectionId });

        return await GetArtistItemsFromMusicVideoIds(dbContext, ids);
    }

    private static Task<List<MusicVideo>> GetArtistItemsFromMusicVideoIds(
        TvContext dbContext,
        IEnumerable<int> musicVideoIds) =>
        dbContext.MusicVideos
            .AsNoTracking()
            .Include(m => m.LibraryPath)
            .ThenInclude(lp => lp.Library)
            .Include(m => m.Artist)
            .ThenInclude(a => a.ArtistMetadata)
            .Include(m => m.MusicVideoMetadata)
            .ThenInclude(mvm => mvm.Subtitles)
            .Include(m => m.MediaVersions)
            .ThenInclude(mv => mv.Chapters)
            .Include(m => m.MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(m => m.MediaVersions)
            .ThenInclude(mv => mv.Streams)
            .Filter(m => musicVideoIds.Contains(m.Id))
            .ToListAsync();

    private static async Task<List<MusicVideo>> GetArtistItemsFromArtistId(TvContext dbContext, int artistId)
    {
        IEnumerable<int> ids = await dbContext.Connection.QueryAsync<int>(
            @"SELECT MusicVideo.Id FROM Artist
            INNER JOIN MusicVideo on Artist.Id = MusicVideo.ArtistId
            WHERE Artist.Id = @ArtistId",
            new { ArtistId = artistId });

        return await GetArtistItemsFromMusicVideoIds(dbContext, ids);
    }

    private static async Task<List<MusicVideo>> GetMusicVideoItems(TvContext dbContext, int collectionId)
    {
        IEnumerable<int> ids = await dbContext.Connection.QueryAsync<int>(
            @"SELECT m.Id FROM CollectionItem ci
            INNER JOIN MusicVideo m ON m.Id = ci.MediaItemId
            WHERE ci.CollectionId = @CollectionId",
            new { CollectionId = collectionId });

        return await GetMusicVideoItems(dbContext, ids);
    }

    private static Task<List<MusicVideo>> GetMusicVideoItems(TvContext dbContext, IEnumerable<int> musicVideoIds) =>
        dbContext.MusicVideos
            .TagWithCallSite()
            .AsNoTracking()
            .Include(m => m.LibraryPath)
            .ThenInclude(lp => lp.Library)
            .Include(m => m.Artist)
            .ThenInclude(a => a.ArtistMetadata)
            .Include(m => m.MusicVideoMetadata)
            .ThenInclude(mvm => mvm.Subtitles)
            .Include(m => m.MusicVideoMetadata)
            .ThenInclude(mvm => mvm.Artists)
            .Include(m => m.MusicVideoMetadata)
            .ThenInclude(mvm => mvm.Directors)
            .Include(m => m.MediaVersions)
            .ThenInclude(mv => mv.Chapters)
            .Include(m => m.MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(m => m.MediaVersions)
            .ThenInclude(mv => mv.Streams)
            .Filter(m => musicVideoIds.Contains(m.Id))
            .ToListAsync();

    private static async Task<List<OtherVideo>> GetOtherVideoItems(TvContext dbContext, int collectionId)
    {
        IEnumerable<int> ids = await dbContext.Connection.QueryAsync<int>(
            @"SELECT o.Id FROM CollectionItem ci
            INNER JOIN OtherVideo o ON o.Id = ci.MediaItemId
            WHERE ci.CollectionId = @CollectionId",
            new { CollectionId = collectionId });

        return await GetOtherVideoItems(dbContext, ids);
    }

    private static Task<List<OtherVideo>> GetOtherVideoItems(TvContext dbContext, IEnumerable<int> otherVideoIds) =>
        dbContext.OtherVideos
            .TagWithCallSite()
            .AsNoTracking()
            .Include(m => m.LibraryPath)
            .ThenInclude(lp => lp.Library)
            .Include(m => m.OtherVideoMetadata)
            .ThenInclude(ovm => ovm.Subtitles)
            .Include(m => m.OtherVideoMetadata)
            .ThenInclude(ovm => ovm.Directors)
            .Include(m => m.MediaVersions)
            .ThenInclude(mv => mv.Chapters)
            .Include(m => m.MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(m => m.MediaVersions)
            .ThenInclude(mv => mv.Streams)
            .Filter(m => otherVideoIds.Contains(m.Id))
            .ToListAsync();

    private static async Task<List<Song>> GetSongItems(TvContext dbContext, int collectionId)
    {
        IEnumerable<int> ids = await dbContext.Connection.QueryAsync<int>(
            @"SELECT s.Id FROM CollectionItem ci
            INNER JOIN Song s ON s.Id = ci.MediaItemId
            WHERE ci.CollectionId = @CollectionId",
            new { CollectionId = collectionId });

        return await GetSongItems(dbContext, ids);
    }

    private static Task<List<Song>> GetSongItems(TvContext dbContext, IEnumerable<int> songIds) =>
        dbContext.Songs
            .AsNoTracking()
            .Include(m => m.LibraryPath)
            .ThenInclude(lp => lp.Library)
            .Include(m => m.SongMetadata)
            .ThenInclude(s => s.Subtitles)
            .Include(m => m.MediaVersions)
            .ThenInclude(mv => mv.Chapters)
            .Include(m => m.MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(m => m.MediaVersions)
            .ThenInclude(mv => mv.Streams)
            .Filter(m => songIds.Contains(m.Id))
            .ToListAsync();

    private static async Task<List<Image>> GetImageItems(TvContext dbContext, int collectionId)
    {
        IEnumerable<int> ids = await dbContext.Connection.QueryAsync<int>(
            @"SELECT i.Id FROM CollectionItem ci
            INNER JOIN Image i ON i.Id = ci.MediaItemId
            WHERE ci.CollectionId = @CollectionId",
            new { CollectionId = collectionId });

        return await GetImageItems(dbContext, ids);
    }

    private static Task<List<Image>> GetImageItems(TvContext dbContext, IEnumerable<int> imageIds) =>
        dbContext.Images
            .AsNoTracking()
            .Include(m => m.LibraryPath)
            .ThenInclude(lp => lp.Library)
            .Include(m => m.ImageMetadata)
            .ThenInclude(im => im.Subtitles)
            .Include(m => m.MediaVersions)
            .ThenInclude(mv => mv.Chapters)
            .Include(m => m.MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(m => m.MediaVersions)
            .ThenInclude(mv => mv.Streams)
            .Filter(m => imageIds.Contains(m.Id))
            .ToListAsync();

    private static async Task<List<RemoteStream>> GetRemoteStreamItems(TvContext dbContext, int collectionId)
    {
        IEnumerable<int> ids = await dbContext.Connection.QueryAsync<int>(
            @"SELECT i.Id FROM CollectionItem ci
            INNER JOIN RemoteStream i ON i.Id = ci.MediaItemId
            WHERE ci.CollectionId = @CollectionId",
            new { CollectionId = collectionId });

        return await GetRemoteStreamItems(dbContext, ids);
    }

    private static Task<List<RemoteStream>> GetRemoteStreamItems(
        TvContext dbContext,
        IEnumerable<int> remoteStreamIds) =>
        dbContext.RemoteStreams
            .AsNoTracking()
            .Include(m => m.RemoteStreamMetadata)
            .ThenInclude(im => im.Subtitles)
            .Include(m => m.MediaVersions)
            .ThenInclude(mv => mv.Chapters)
            .Include(m => m.MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Filter(m => remoteStreamIds.Contains(m.Id))
            .ToListAsync();

    private static async Task<List<Episode>> GetShowItems(TvContext dbContext, int collectionId)
    {
        IEnumerable<int> ids = await dbContext.Connection.QueryAsync<int>(
            """
            SELECT Episode.Id FROM CollectionItem ci
                INNER JOIN `Show` ON `Show`.Id = ci.MediaItemId
                INNER JOIN Season ON Season.ShowId = `Show`.Id
                INNER JOIN Episode ON Episode.SeasonId = Season.Id
                WHERE ci.CollectionId = @CollectionId
            """,
            new { CollectionId = collectionId });

        return await GetShowItemsFromEpisodeIds(dbContext, ids);
    }

    private static Task<List<Episode>> GetShowItemsFromEpisodeIds(TvContext dbContext, IEnumerable<int> episodeIds) =>
        dbContext.Episodes
            .AsNoTracking()
            .Include(e => e.EpisodeMetadata)
            .ThenInclude(em => em.Subtitles)
            .Include(e => e.MediaVersions)
            .ThenInclude(mv => mv.Chapters)
            .Include(m => m.MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(e => e.Season)
            .ThenInclude(s => s.Show)
            .ThenInclude(s => s.ShowMetadata)
            .Filter(e => episodeIds.Contains(e.Id))
            .ToListAsync();

    private static async Task<List<Episode>> GetShowItemsFromShowId(TvContext dbContext, int showId)
    {
        IEnumerable<int> ids = await dbContext.Connection.QueryAsync<int>(
            @"SELECT Episode.Id FROM `Show`
            INNER JOIN Season ON Season.ShowId = `Show`.Id
            INNER JOIN Episode ON Episode.SeasonId = Season.Id
            WHERE `Show`.Id = @ShowId",
            new { ShowId = showId });

        return await GetShowItemsFromEpisodeIds(dbContext, ids);
    }

    private static async Task<List<Episode>> GetSeasonItems(TvContext dbContext, int collectionId)
    {
        IEnumerable<int> ids = await dbContext.Connection.QueryAsync<int>(
            @"SELECT Episode.Id FROM CollectionItem ci
            INNER JOIN Season ON Season.Id = ci.MediaItemId
            INNER JOIN Episode ON Episode.SeasonId = Season.Id
            WHERE ci.CollectionId = @CollectionId",
            new { CollectionId = collectionId });

        return await GetSeasonItemsFromEpisodeIds(dbContext, ids);
    }

    private static Task<List<Episode>> GetSeasonItemsFromEpisodeIds(TvContext dbContext, IEnumerable<int> episodeIds) =>
        dbContext.Episodes
            .AsNoTracking()
            .Include(e => e.EpisodeMetadata)
            .ThenInclude(em => em.Subtitles)
            .Include(e => e.MediaVersions)
            .ThenInclude(mv => mv.Chapters)
            .Include(m => m.MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(e => e.Season)
            .ThenInclude(s => s.Show)
            .ThenInclude(s => s.ShowMetadata)
            .Filter(e => episodeIds.Contains(e.Id))
            .ToListAsync();

    private static async Task<List<Episode>> GetSeasonItemsFromSeasonId(TvContext dbContext, int seasonId)
    {
        IEnumerable<int> ids = await dbContext.Connection.QueryAsync<int>(
            @"SELECT Episode.Id FROM Season
            INNER JOIN Episode ON Episode.SeasonId = Season.Id
            WHERE Season.Id = @SeasonId",
            new { SeasonId = seasonId });

        return await GetSeasonItemsFromEpisodeIds(dbContext, ids);
    }

    private static async Task<List<Episode>> GetEpisodeItems(TvContext dbContext, int collectionId)
    {
        IEnumerable<int> ids = await dbContext.Connection.QueryAsync<int>(
            @"SELECT Episode.Id FROM CollectionItem ci
            INNER JOIN Episode ON Episode.Id = ci.MediaItemId
            WHERE ci.CollectionId = @CollectionId",
            new { CollectionId = collectionId });

        return await GetEpisodeItems(dbContext, ids);
    }

    private static Task<List<Episode>> GetEpisodeItems(TvContext dbContext, IEnumerable<int> episodeIds) =>
        dbContext.Episodes
            .TagWithCallSite()
            .AsNoTracking()
            .Include(e => e.LibraryPath)
            .ThenInclude(lp => lp.Library)
            .Include(e => e.EpisodeMetadata)
            .ThenInclude(em => em.Subtitles)
            .Include(e => e.EpisodeMetadata)
            .ThenInclude(em => em.Directors)
            .Include(e => e.MediaVersions)
            .ThenInclude(mv => mv.Chapters)
            .Include(m => m.MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(m => m.MediaVersions)
            .ThenInclude(mv => mv.Streams)
            .Include(e => e.Season)
            .ThenInclude(s => s.Show)
            .ThenInclude(s => s.ShowMetadata)
            .Filter(e => episodeIds.Contains(e.Id))
            .ToListAsync();

    public async Task<Option<Collection>> GetCollectionForCards(int id, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Collections
            .AsNoTracking()
            .Include(c => c.CollectionItems)
            .Include(c => c.MediaItems)
            .ThenInclude(i => i.LibraryPath)
            .Include(c => c.MediaItems)
            .ThenInclude(i => (i as Movie).MovieMetadata)
            .ThenInclude(mm => mm.Artwork)
            .Include(c => c.MediaItems)
            .ThenInclude(i => (i as Movie).MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(c => c.MediaItems)
            .ThenInclude(i => (i as Artist).ArtistMetadata)
            .ThenInclude(mvm => mvm.Artwork)
            .Include(c => c.MediaItems)
            .ThenInclude(i => (i as MusicVideo).MusicVideoMetadata)
            .ThenInclude(mvm => mvm.Artwork)
            .Include(c => c.MediaItems)
            .ThenInclude(i => (i as MusicVideo).Artist)
            .ThenInclude(a => a.ArtistMetadata)
            .Include(c => c.MediaItems)
            .ThenInclude(i => (i as MusicVideo).MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(c => c.MediaItems)
            .ThenInclude(i => (i as Show).ShowMetadata)
            .ThenInclude(sm => sm.Artwork)
            .Include(c => c.MediaItems)
            .ThenInclude(i => (i as Season).SeasonMetadata)
            .ThenInclude(sm => sm.Artwork)
            .Include(c => c.MediaItems)
            .ThenInclude(i => (i as Season).Show)
            .ThenInclude(s => s.ShowMetadata)
            .Include(c => c.MediaItems)
            .ThenInclude(i => (i as Episode).EpisodeMetadata)
            .ThenInclude(em => em.Artwork)
            .Include(c => c.MediaItems)
            .ThenInclude(i => (i as Episode).EpisodeMetadata)
            .ThenInclude(em => em.Directors)
            .Include(c => c.MediaItems)
            .ThenInclude(i => (i as Episode).EpisodeMetadata)
            .ThenInclude(em => em.Writers)
            .Include(c => c.MediaItems)
            .ThenInclude(i => (i as Episode).Season)
            .ThenInclude(s => s.Show)
            .ThenInclude(s => s.ShowMetadata)
            .ThenInclude(sm => sm.Artwork)
            .Include(c => c.MediaItems)
            .ThenInclude(i => (i as Episode).Season)
            .ThenInclude(s => s.SeasonMetadata)
            .ThenInclude(sm => sm.Artwork)
            .Include(c => c.MediaItems)
            .ThenInclude(i => (i as Episode).MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(c => c.MediaItems)
            .ThenInclude(i => (i as OtherVideo).OtherVideoMetadata)
            .ThenInclude(ovm => ovm.Artwork)
            .Include(c => c.MediaItems)
            .ThenInclude(i => (i as OtherVideo).MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(c => c.MediaItems)
            .ThenInclude(i => (i as Song).SongMetadata)
            .ThenInclude(ovm => ovm.Artwork)
            .Include(c => c.MediaItems)
            .ThenInclude(i => (i as Song).MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(c => c.MediaItems)
            .ThenInclude(i => (i as Image).ImageMetadata)
            .ThenInclude(ovm => ovm.Artwork)
            .Include(c => c.MediaItems)
            .ThenInclude(i => (i as Image).MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(c => c.MediaItems)
            .ThenInclude(i => (i as RemoteStream).RemoteStreamMetadata)
            .ThenInclude(ovm => ovm.Artwork)
            .Include(c => c.MediaItems)
            .ThenInclude(i => (i as RemoteStream).MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .SelectOneAsync(c => c.Id, c => c.Id == id, cancellationToken);
    }

    public async Task<List<Collection>> GetAllCollections(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Collections.ToListAsync(cancellationToken);
    }

    public async Task<List<Playlist>> GetAllPlaylists(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Playlists
            .AsNoTracking()
            .Include(p => p.Items)
            .OrderBy(p => p.Name)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<SmartCollection>> GetAllSmartCollections(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.SmartCollections
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }

    public async Task<Option<Collection>> GetCollectionById(int id, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Collections
            .AsNoTracking()
            .SelectOneAsync(c => c.Id, c => c.Id == id, cancellationToken);
    }

    public async Task<(int Count, List<CollectionPageRow> Items)> GetPagedCollections(
        string query,
        int pageNum,
        int pageSize,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        int count = await dbContext.Collections.CountAsync(cancellationToken);

        IQueryable<Collection> dbQuery = dbContext.Collections.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query))
        {
            dbQuery = dbQuery.Where(c => EF.Functions.Like(c.Name, $"%{query}%"));
        }

        List<CollectionPageRow> page = await dbQuery
            .OrderBy(c => c.Name)
            .Skip(pageNum * pageSize)
            .Take(pageSize)
            .Select(c => new CollectionPageRow(
                c.Id,
                c.Name,
                c.UseCustomPlaybackOrder,
                c.CollectionItems.Count))
            .ToListAsync(cancellationToken);

        return (count, page);
    }

    public async Task<(int Count, List<ExternalCollection> Items)> GetPagedExternalCollections(
        string query,
        int pageNum,
        int pageSize,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        IQueryable<ExternalCollection> dbQuery = dbContext.ExternalCollections.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query))
        {
            dbQuery = dbQuery.Where(e =>
                EF.Functions.Like(e.Name, $"%{query}%") ||
                EF.Functions.Like(e.ExternalId, $"%{query}%") ||
                EF.Functions.Like(e.Url, $"%{query}%"));
        }

        int count = await dbQuery.CountAsync(cancellationToken);

        List<ExternalCollection> page = await dbQuery
            .OrderBy(e => e.Name)
            .Skip(pageNum * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (count, page);
    }

    public async Task<(int Count, List<SmartCollection> Items)> GetPagedSmartCollections(
        string query,
        int pageNum,
        int pageSize,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        int count = await dbContext.SmartCollections.CountAsync(cancellationToken);

        IQueryable<SmartCollection> dbQuery = dbContext.SmartCollections.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query))
        {
            dbQuery = dbQuery.Where(sc => EF.Functions.Like(sc.Name, $"%{query}%"));
        }

        List<SmartCollection> page = await dbQuery
            .OrderBy(s => s.Name)
            .Skip(pageNum * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (count, page);
    }

    public async Task<Option<Playlist>> GetPlaylistById(int id, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Playlists
            .SelectOneAsync(b => b.Id, b => b.Id == id, cancellationToken);
    }

    public async Task<List<PlaylistItem>> GetPlaylistItemsForEdit(int playlistId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.PlaylistItems
            .AsNoTracking()
            .Filter(i => i.PlaylistId == playlistId)
            .Include(i => i.Collection)
            .Include(i => i.SmartCollection)
            .Include(i => i.Commercials)
                .ThenInclude(c => c.CommercialPreset)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Season).SeasonMetadata)
            .ThenInclude(sm => sm.Artwork)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Season).Show)
            .ThenInclude(s => s.ShowMetadata)
            .ThenInclude(sm => sm.Artwork)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Show).ShowMetadata)
            .ThenInclude(sm => sm.Artwork)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Artist).ArtistMetadata)
            .ThenInclude(am => am.Artwork)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Movie).MovieMetadata)
            .ThenInclude(mm => mm.Artwork)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Episode).EpisodeMetadata)
            .ThenInclude(mm => mm.Artwork)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Episode).Season)
            .ThenInclude(s => s.Show)
            .ThenInclude(s => s.ShowMetadata)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as MusicVideo).MusicVideoMetadata)
            .ThenInclude(mm => mm.Artwork)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as MusicVideo).Artist)
            .ThenInclude(a => a.ArtistMetadata)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as OtherVideo).OtherVideoMetadata)
            .ThenInclude(mm => mm.Artwork)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Song).SongMetadata)
            .ThenInclude(mm => mm.Artwork)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Image).ImageMetadata)
            .ThenInclude(mm => mm.Artwork)
            .ToListAsync(cancellationToken);
    }

    public async Task<Option<SmartCollection>> GetSmartCollectionById(int id, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.SmartCollections
            .AsNoTracking()
            .SelectOneAsync(c => c.Id, c => c.Id == id, cancellationToken);
    }

    public async Task<Either<BaseError, bool>> AddItemToCollection<TMediaItem>(
        int collectionId,
        int mediaItemId,
        string notFoundError,
        CancellationToken cancellationToken) where TMediaItem : MediaItem
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        Option<Collection> maybeCollection = await dbContext.Collections
            .Include(c => c.MediaItems)
            .SelectOneAsync(c => c.Id, c => c.Id == collectionId, cancellationToken);

        if (maybeCollection.IsNone)
        {
            return BaseError.New("Collection does not exist.");
        }

        Option<TMediaItem> maybeItem = await dbContext.Set<TMediaItem>()
            .SelectOneAsync(x => x.Id, x => x.Id == mediaItemId, cancellationToken);

        if (maybeItem.IsNone)
        {
            return BaseError.New(notFoundError);
        }

        Collection collection = maybeCollection.First();
        TMediaItem item = maybeItem.First();
        collection.MediaItems.Add(item);
        return await dbContext.SaveChangesAsync(cancellationToken) > 0;
    }

    public async Task<Either<BaseError, List<int>>> AddItemsToCollection(
        int collectionId,
        List<int> mediaItemIds,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        Option<Collection> maybeCollection = await dbContext.Collections
            .Include(c => c.MediaItems)
            .SelectOneAsync(c => c.Id, c => c.Id == collectionId, cancellationToken);

        if (maybeCollection.IsNone)
        {
            return BaseError.New("Collection does not exist.");
        }

        Collection collection = maybeCollection.First();
        var toAddIds = mediaItemIds.Where(item => collection.MediaItems.All(mi => mi.Id != item)).ToList();
        List<MediaItem> toAdd = await dbContext.MediaItems
            .Filter(mi => toAddIds.Contains(mi.Id))
            .ToListAsync(cancellationToken);

        collection.MediaItems.AddRange(toAdd);
        if (await dbContext.SaveChangesAsync(cancellationToken) > 0)
        {
            return toAddIds;
        }

        return new List<int>();
    }

    public async Task<Either<BaseError, Unit>> AddItemToPlaylist<TMediaItem>(
        int playlistId,
        int mediaItemId,
        CollectionType collectionType,
        string notFoundError,
        CancellationToken cancellationToken) where TMediaItem : MediaItem
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        Option<Playlist> maybePlaylist = await dbContext.Playlists
            .Include(c => c.Items)
            .SelectOneAsync(c => c.Id, c => c.Id == playlistId, cancellationToken);

        if (maybePlaylist.IsNone)
        {
            return BaseError.New("Playlist does not exist.");
        }

        Option<TMediaItem> maybeItem = await dbContext.Set<TMediaItem>()
            .SelectOneAsync(x => x.Id, x => x.Id == mediaItemId, cancellationToken);

        if (maybeItem.IsNone)
        {
            return BaseError.New(notFoundError);
        }

        Playlist playlist = maybePlaylist.First();
        int index = playlist.Items.Count > 0 ? playlist.Items.Max(i => i.Index) + 1 : 0;

        var playlistItem = new PlaylistItem
        {
            Index = index,
            CollectionType = collectionType,
            MediaItemId = maybeItem.First().Id,
            PlaybackOrder = PlaybackOrder.Shuffle,
            IncludeInProgramGuide = true
        };

        playlist.Items.Add(playlistItem);
        await dbContext.SaveChangesAsync(cancellationToken);
        return Unit.Default;
    }

    public async Task<Either<BaseError, Unit>> AddItemsToPlaylist(
        int playlistId,
        Dictionary<CollectionType, List<int>> itemsByType,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        Option<Playlist> maybePlaylist = await dbContext.Playlists
            .Include(c => c.Items)
            .SelectOneAsync(c => c.Id, c => c.Id == playlistId, cancellationToken);

        if (maybePlaylist.IsNone)
        {
            return BaseError.New("Playlist does not exist.");
        }

        Playlist playlist = maybePlaylist.First();
        int index = playlist.Items.Count > 0 ? playlist.Items.Max(i => i.Index) + 1 : 0;

        foreach ((CollectionType collectionType, List<int> ids) in itemsByType)
        {
            foreach (int id in ids)
            {
                var item = new PlaylistItem
                {
                    Index = index++,
                    CollectionType = collectionType,
                    MediaItemId = id,
                    PlaybackOrder = PlaybackOrder.Shuffle,
                    IncludeInProgramGuide = true
                };

                playlist.Items.Add(item);
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return Unit.Default;
    }

    public async Task<Either<BaseError, List<int>>> RemoveItemsFromCollection(
        int collectionId,
        List<int> mediaItemIds,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        Option<Collection> maybeCollection = await dbContext.Collections
            .Include(c => c.MediaItems)
            .SelectOneAsync(c => c.Id, c => c.Id == collectionId, cancellationToken);

        if (maybeCollection.IsNone)
        {
            return BaseError.New("Collection does not exist.");
        }

        Collection collection = maybeCollection.First();
        var itemsToRemove = collection.MediaItems
            .Filter(m => mediaItemIds.Contains(m.Id))
            .ToList();

        itemsToRemove.ForEach(m => collection.MediaItems.Remove(m));

        if (itemsToRemove.Count != 0 && await dbContext.SaveChangesAsync(cancellationToken) > 0)
        {
            return itemsToRemove.Select(mi => mi.Id).ToList();
        }

        return new List<int>();
    }

    public async Task<Either<BaseError, bool>> ReorderCollectionItems(
        int collectionId,
        List<(int MediaItemId, int OrderIndex)> items,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        Option<Collection> maybeCollection = await dbContext.Collections
            .Include(c => c.CollectionItems)
            .SelectOneAsync(c => c.Id, c => c.Id == collectionId, cancellationToken);

        if (maybeCollection.IsNone)
        {
            return BaseError.NotFound("Collection does not exist.");
        }

        Collection collection = maybeCollection.First();
        foreach ((int mediaItemId, int orderIndex) in items)
        {
            Option<CollectionItem> maybeCollectionItem = collection.CollectionItems
                .FirstOrDefault(ci => ci.MediaItemId == mediaItemId);

            if (maybeCollectionItem.IsNone)
            {
                return BaseError.BadRequest(
                    $"Collection {collectionId} does not contain media item {mediaItemId}");
            }

            foreach (CollectionItem collectionItem in maybeCollectionItem)
            {
                collectionItem.OrderIndex = orderIndex;
                collectionItem.CustomIndex = orderIndex;
            }
        }

        return await dbContext.SaveChangesAsync(cancellationToken) > 0;
    }

    public async Task<Either<BaseError, bool>> UpdateCollectionCustomOrder(
        int collectionId,
        List<(int MediaItemId, int CustomIndex)> orders,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        Option<Collection> maybeCollection = await dbContext.Collections
            .Include(c => c.CollectionItems)
            .SelectOneAsync(c => c.Id, c => c.Id == collectionId, cancellationToken);

        if (maybeCollection.IsNone)
        {
            return BaseError.NotFound("Collection does not exist.");
        }

        Collection collection = maybeCollection.First();
        foreach ((int mediaItemId, int customIndex) in orders)
        {
            Option<CollectionItem> maybeCollectionItem = collection.CollectionItems
                .FirstOrDefault(ci => ci.MediaItemId == mediaItemId);

            if (maybeCollectionItem.IsNone)
            {
                return BaseError.BadRequest(
                    $"Collection {collectionId} does not contain media item {mediaItemId}");
            }

            foreach (CollectionItem collectionItem in maybeCollectionItem)
            {
                collectionItem.CustomIndex = customIndex;
                collectionItem.OrderIndex = customIndex;
            }
        }

        return await dbContext.SaveChangesAsync(cancellationToken) > 0;
    }

    public async Task<Either<BaseError, Collection>> CreateCollection(string name, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        bool duplicateName = await dbContext.Collections.AnyAsync(c => c.Name == name, cancellationToken);
        if (duplicateName)
        {
            return BaseError.New("Collection name must be unique");
        }

        var collection = new Collection
        {
            Name = name,
            MediaItems = new List<MediaItem>()
        };

        await dbContext.Collections.AddAsync(collection, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return collection;
    }

    public async Task<Either<BaseError, bool>> UpdateCollection(
        int collectionId,
        string name,
        Option<bool> useCustomPlaybackOrder,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        Option<Collection> maybeCollection = await dbContext.Collections
            .SelectOneAsync(c => c.Id, c => c.Id == collectionId, cancellationToken);

        if (maybeCollection.IsNone)
        {
            return BaseError.New("Collection does not exist.");
        }

        bool duplicateName = await dbContext.Collections
            .AnyAsync(c => c.Id != collectionId && c.Name == name, cancellationToken);

        if (duplicateName)
        {
            return BaseError.New("Collection name must be unique");
        }

        Collection collection = maybeCollection.First();
        collection.Name = name;
        foreach (bool useCustom in useCustomPlaybackOrder)
        {
            collection.UseCustomPlaybackOrder = useCustom;
        }

        return await dbContext.SaveChangesAsync(cancellationToken) > 0;
    }

    public async Task<Either<BaseError, List<int>>> DeleteCollection(
        int collectionId,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        Option<Collection> maybeCollection = await dbContext.Collections
            .SelectOneAsync(c => c.Id, c => c.Id == collectionId, cancellationToken);

        if (maybeCollection.IsNone)
        {
            return BaseError.New($"Collection {collectionId} does not exist.");
        }

        var itemIds = (await GetItems(collectionId)).Map(i => i.Id).ToList();
        dbContext.Collections.Remove(maybeCollection.First());
        await dbContext.SaveChangesAsync(cancellationToken);
        return itemIds;
    }

    public async Task<Either<BaseError, Playlist>> CreatePlaylist(string name, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        bool duplicate = await dbContext.Playlists.AnyAsync(r => r.Name == name, cancellationToken);
        if (duplicate)
        {
            return BaseError.New($"A playlist named \"{name}\" already exists");
        }

        var playlist = new Playlist { Name = name };
        await dbContext.Playlists.AddAsync(playlist, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return playlist;
    }

    public async Task<Either<BaseError, Playlist>> UpdatePlaylist(
        int playlistId,
        string name,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        Playlist playlist = await dbContext.Playlists
            .FirstOrDefaultAsync(p => p.Id == playlistId, cancellationToken);

        if (playlist == null)
        {
            return BaseError.New($"Playlist with ID {playlistId} not found");
        }

        if (playlist.IsSystem)
        {
            return BaseError.New("System playlists cannot be modified");
        }

        bool duplicate = await dbContext.Playlists
            .AnyAsync(r => r.Id != playlistId && r.Name == name, cancellationToken);

        if (duplicate)
        {
            return BaseError.New($"A playlist named \"{name}\" already exists");
        }

        playlist.Name = name.Trim();
        await dbContext.SaveChangesAsync(cancellationToken);
        return playlist;
    }

    public async Task<Option<BaseError>> DeletePlaylist(int playlistId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        Option<Playlist> maybePlaylist = await dbContext.Playlists
            .SelectOneAsync(p => p.Id, p => p.Id == playlistId, cancellationToken);

        foreach (Playlist playlist in maybePlaylist)
        {
            if (playlist.IsSystem)
            {
                return BaseError.New("Cannot delete system (generated) playlist");
            }

            dbContext.Playlists.Remove(playlist);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return maybePlaylist.Match(
            _ => Option<BaseError>.None,
            () => BaseError.New($"Playlist {playlistId} does not exist."));
    }

    public async Task<Either<BaseError, List<PlaylistItem>>> ReplacePlaylistItems(
        int playlistId,
        string name,
        List<PlaylistItem> items,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        Option<Playlist> maybePlaylist = await dbContext.Playlists
            .Include(b => b.Items)
                .ThenInclude(i => i.Commercials)
            .SelectOneAsync(b => b.Id, b => b.Id == playlistId, cancellationToken);

        if (maybePlaylist.IsNone)
        {
            return BaseError.New("[PlaylistId] does not exist.");
        }

        Playlist playlist = maybePlaylist.First();
        playlist.Name = name;

        dbContext.RemoveRange(playlist.Items);
        playlist.Items = items;

        await dbContext.SaveChangesAsync(cancellationToken);

        return await dbContext.PlaylistItems
            .AsNoTracking()
            .Where(i => i.PlaylistId == playlist.Id)
            .OrderBy(i => i.Index)
            .Include(i => i.Collection)
            .Include(i => i.SmartCollection)
            .Include(i => i.Commercials)
                .ThenInclude(c => c.CommercialPreset)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Season).SeasonMetadata)
            .ThenInclude(sm => sm.Artwork)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Season).Show)
            .ThenInclude(s => s.ShowMetadata)
            .ThenInclude(sm => sm.Artwork)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Show).ShowMetadata)
            .ThenInclude(sm => sm.Artwork)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Artist).ArtistMetadata)
            .ThenInclude(am => am.Artwork)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Movie).MovieMetadata)
            .ThenInclude(mm => mm.Artwork)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Episode).EpisodeMetadata)
            .ThenInclude(mm => mm.Artwork)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Episode).Season)
            .ThenInclude(s => s.Show)
            .ThenInclude(s => s.ShowMetadata)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as MusicVideo).MusicVideoMetadata)
            .ThenInclude(mm => mm.Artwork)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as MusicVideo).Artist)
            .ThenInclude(a => a.ArtistMetadata)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as OtherVideo).OtherVideoMetadata)
            .ThenInclude(mm => mm.Artwork)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Song).SongMetadata)
            .ThenInclude(mm => mm.Artwork)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Image).ImageMetadata)
            .ThenInclude(mm => mm.Artwork)
            .ToListAsync(cancellationToken);
    }

    public async Task<Either<BaseError, SmartCollection>> CreateSmartCollection(
        string name,
        string query,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        bool duplicateName = await dbContext.SmartCollections.AnyAsync(c => c.Name == name, cancellationToken);
        if (duplicateName)
        {
            return BaseError.Conflict("SmartCollection name must be unique");
        }

        var smartCollection = new SmartCollection
        {
            Name = name,
            Query = query
        };

        await dbContext.SmartCollections.AddAsync(smartCollection, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return smartCollection;
    }

    public async Task<Either<BaseError, bool>> UpdateSmartCollection(
        int id,
        string name,
        string query,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        bool duplicateName = await dbContext.SmartCollections
            .AnyAsync(c => c.Id != id && c.Name == name, cancellationToken);

        if (duplicateName)
        {
            return BaseError.Conflict("SmartCollection name must be unique");
        }

        Option<SmartCollection> maybeSmartCollection = await dbContext.SmartCollections
            .SelectOneAsync(c => c.Id, c => c.Id == id, cancellationToken);

        if (maybeSmartCollection.IsNone)
        {
            return BaseError.NotFound($"SmartCollection {id} does not exist.");
        }

        SmartCollection smartCollection = maybeSmartCollection.First();
        smartCollection.Query = query;
        smartCollection.Name = name;

        return await dbContext.SaveChangesAsync(cancellationToken) > 0;
    }

    public async Task<Either<BaseError, Unit>> DeleteSmartCollection(int id, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        Option<SmartCollection> maybeSmartCollection = await dbContext.SmartCollections
            .SelectOneAsync(c => c.Id, c => c.Id == id, cancellationToken);

        if (maybeSmartCollection.IsNone)
        {
            return BaseError.NotFound($"SmartCollection {id} does not exist.");
        }

        dbContext.SmartCollections.Remove(maybeSmartCollection.First());
        await dbContext.SaveChangesAsync(cancellationToken);
        return Unit.Default;
    }

    public async Task<Option<MediaItem>> GetMediaItemForPreview(
        int mediaItemId,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.MediaItems
            .AsNoTracking()
            .Include(mi => (mi as Movie).MovieMetadata)
            .Include(mi => (mi as Movie).MediaVersions)
            .Include(mi => (mi as MusicVideo).MusicVideoMetadata)
            .Include(mi => (mi as MusicVideo).MediaVersions)
            .Include(mi => (mi as MusicVideo).Artist)
            .ThenInclude(mm => mm.ArtistMetadata)
            .Include(mi => (mi as Episode).EpisodeMetadata)
            .Include(mi => (mi as Episode).MediaVersions)
            .Include(mi => (mi as Episode).Season)
            .ThenInclude(s => s.SeasonMetadata)
            .Include(mi => (mi as Episode).Season.Show)
            .ThenInclude(s => s.ShowMetadata)
            .Include(mi => (mi as OtherVideo).OtherVideoMetadata)
            .Include(mi => (mi as OtherVideo).MediaVersions)
            .Include(mi => (mi as Song).SongMetadata)
            .Include(mi => (mi as Song).MediaVersions)
            .Include(mi => (mi as Image).ImageMetadata)
            .Include(mi => (mi as Image).MediaVersions)
            .SelectOneAsync(mi => mi.Id, mi => mi.Id == mediaItemId, cancellationToken);
    }

    public async Task<bool> CollectionOrExternalNameExists(string name, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Collections.AnyAsync(c => c.Name == name, cancellationToken) ||
               await dbContext.ExternalCollections.AnyAsync(e => e.Name == name, cancellationToken);
    }

    public async Task<bool> TraktExternalCollectionExists(string externalId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.ExternalCollections
            .AnyAsync(e => e.Provider == ExternalCollectionProvider.Trakt && e.ExternalId == externalId, cancellationToken);
    }

    public async Task<ExternalCollection> CreateExternalCollection(
        string name,
        string description,
        ExternalCollectionProvider provider,
        string externalId,
        string url,
        bool autoSync,
        int syncFrequencyHours,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var collection = new Collection
        {
            Name = name,
            UseCustomPlaybackOrder = true,
            CollectionItems = []
        };

        await dbContext.Collections.AddAsync(collection, cancellationToken);

        var externalCollection = new ExternalCollection
        {
            Name = name,
            Description = description,
            Provider = provider,
            ExternalId = externalId,
            Url = url,
            AutoSync = autoSync,
            SyncFrequencyHours = syncFrequencyHours,
            ItemCount = 0,
            LastSync = null,
            LastSyncResult = null,
            Collection = collection
        };

        await dbContext.ExternalCollections.AddAsync(externalCollection, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return externalCollection;
    }

    public async Task<Either<BaseError, Unit>> DeleteExternalCollection(
        int externalCollectionId,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        ExternalCollection externalCollection = await dbContext.ExternalCollections
            .Include(e => e.Collection)
            .FirstOrDefaultAsync(e => e.Id == externalCollectionId, cancellationToken);

        if (externalCollection is null)
        {
            return BaseError.New($"ExternalCollection with id {externalCollectionId} not found.");
        }

        if (externalCollection.Collection != null)
        {
            dbContext.Collections.Remove(externalCollection.Collection);
        }

        dbContext.ExternalCollections.Remove(externalCollection);
        await dbContext.SaveChangesAsync(cancellationToken);
        return Unit.Default;
    }

    public async Task<List<int>> GetAllExternalCollectionIds(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.ExternalCollections
            .Select(e => e.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<ExternalCollection>> GetAutoSyncExternalCollections(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.ExternalCollections
            .Where(e => e.AutoSync)
            .ToListAsync(cancellationToken);
    }

    public async Task<Option<ExternalCollection>> GetExternalCollectionById(
        int id,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.ExternalCollections
            .FirstOrDefaultAsync(e => e.Id == id, cancellationToken)
            .Map(Optional);
    }

    public async Task RecordExternalCollectionSyncFailure(
        int id,
        string errorMessage,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        ExternalCollection externalCollection = await dbContext.ExternalCollections
            .FirstOrDefaultAsync(e => e.Id == id, cancellationToken);

        if (externalCollection != null)
        {
            externalCollection.LastSync = DateTimeOffset.UtcNow;
            externalCollection.LastSyncResult = errorMessage;
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task RecordTraktSyncFailure(
        string externalId,
        string errorMessage,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        ExternalCollection existing = await dbContext.ExternalCollections
            .FirstOrDefaultAsync(e => e.Provider == ExternalCollectionProvider.Trakt && e.ExternalId == externalId, cancellationToken);

        if (existing != null)
        {
            existing.LastSync = DateTimeOffset.UtcNow;
            existing.LastSyncResult = errorMessage;
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task<ExternalCollection> SyncTraktExternalCollection(
        string externalId,
        string url,
        string name,
        string description,
        int syncFrequencyHours,
        bool autoSync,
        List<(int MediaItemId, int Rank)> items,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        ExternalCollection externalCollection = await dbContext.ExternalCollections
            .Include(e => e.Collection)
            .ThenInclude(c => c.CollectionItems)
            .FirstOrDefaultAsync(e => e.Provider == ExternalCollectionProvider.Trakt && e.ExternalId == externalId, cancellationToken);

        if (externalCollection is null)
        {
            var collection = new Collection
            {
                Name = name,
                UseCustomPlaybackOrder = true,
                CollectionItems = []
            };

            externalCollection = new ExternalCollection
            {
                Provider = ExternalCollectionProvider.Trakt,
                ExternalId = externalId,
                Collection = collection
            };

            await dbContext.ExternalCollections.AddAsync(externalCollection, cancellationToken);
        }

        if (externalCollection.Collection is null)
        {
            externalCollection.Collection = new Collection
            {
                Name = name,
                UseCustomPlaybackOrder = true,
                CollectionItems = []
            };
        }

        externalCollection.Name = name;
        externalCollection.Description = description;
        externalCollection.Url = url;
        externalCollection.SyncFrequencyHours = syncFrequencyHours;
        externalCollection.AutoSync = autoSync;
        externalCollection.LastSync = DateTimeOffset.UtcNow;
        externalCollection.LastSyncResult = "Success";

        var matchedMediaItemIds = items.Select(i => i.MediaItemId).ToHashSet();

        Collection localCollection = externalCollection.Collection;
        localCollection.CollectionItems ??= [];
        localCollection.CollectionItems.RemoveAll(ci => !matchedMediaItemIds.Contains(ci.MediaItemId));

        foreach ((int mediaItemId, int rank) in items)
        {
            CollectionItem existingItem = localCollection.CollectionItems.FirstOrDefault(ci => ci.MediaItemId == mediaItemId);
            if (existingItem != null)
            {
                existingItem.OrderIndex = rank;
            }
            else
            {
                localCollection.CollectionItems.Add(new CollectionItem
                {
                    Collection = localCollection,
                    MediaItemId = mediaItemId,
                    OrderIndex = rank
                });
            }
        }

        externalCollection.ItemCount = localCollection.CollectionItems.Count;

        await dbContext.SaveChangesAsync(cancellationToken);
        return externalCollection;
    }

    public async Task<Option<int>> IdentifyTraktMovie(
        List<string> guids,
        string title,
        int? year,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        Option<int> maybeByGuid = await dbContext.MovieMetadata
            .AsNoTracking()
            .Filter(mm => mm.Guids.Any(g => guids.Contains(g.Guid)))
            .FirstOrDefaultAsync(cancellationToken)
            .Map(Optional)
            .MapT(mm => mm.MovieId);

        if (maybeByGuid.IsSome)
        {
            return maybeByGuid;
        }

        return await dbContext.MovieMetadata
            .AsNoTracking()
            .Filter(mm => mm.Title == title && mm.Year == year)
            .FirstOrDefaultAsync(cancellationToken)
            .Map(Optional)
            .MapT(mm => mm.MovieId);
    }

    public async Task<Option<int>> IdentifyTraktShow(
        List<string> guids,
        string title,
        int? year,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        Option<int> maybeByGuid = await dbContext.ShowMetadata
            .AsNoTracking()
            .Filter(sm => sm.Guids.Any(g => guids.Contains(g.Guid)))
            .FirstOrDefaultAsync(cancellationToken)
            .Map(Optional)
            .MapT(sm => sm.ShowId);

        if (maybeByGuid.IsSome)
        {
            return maybeByGuid;
        }

        return await dbContext.ShowMetadata
            .AsNoTracking()
            .Filter(sm => sm.Title == title && sm.Year == year)
            .FirstOrDefaultAsync(cancellationToken)
            .Map(Optional)
            .MapT(sm => sm.ShowId);
    }

    public async Task<Option<int>> IdentifyTraktSeason(
        List<string> guids,
        string title,
        int? season,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        Option<int> maybeByGuid = await dbContext.SeasonMetadata
            .AsNoTracking()
            .Filter(sm => sm.Guids.Any(g => guids.Contains(g.Guid)))
            .FirstOrDefaultAsync(cancellationToken)
            .Map(Optional)
            .MapT(sm => sm.SeasonId);

        if (maybeByGuid.IsSome)
        {
            return maybeByGuid;
        }

        return await dbContext.Seasons
            .AsNoTracking()
            .Filter(s => s.SeasonNumber == season && s.Show.ShowMetadata.Any(sm => sm.Title == title))
            .FirstOrDefaultAsync(cancellationToken)
            .Map(Optional)
            .MapT(s => s.Id);
    }

    public async Task<Option<int>> IdentifyTraktEpisode(
        List<string> guids,
        string title,
        int? season,
        int? episode,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        Option<int> maybeByGuid = await dbContext.EpisodeMetadata
            .AsNoTracking()
            .Filter(em => em.Guids.Any(g => guids.Contains(g.Guid)))
            .FirstOrDefaultAsync(cancellationToken)
            .Map(Optional)
            .MapT(em => em.EpisodeId);

        if (maybeByGuid.IsSome)
        {
            return maybeByGuid;
        }

        return await dbContext.EpisodeMetadata
            .AsNoTracking()
            .Filter(em => em.EpisodeNumber == episode && em.Episode.Season.SeasonNumber == season &&
                          em.Episode.Season.Show.ShowMetadata.Any(sm => sm.Title == title))
            .FirstOrDefaultAsync(cancellationToken)
            .Map(Optional)
            .MapT(em => em.EpisodeId);
    }
}
