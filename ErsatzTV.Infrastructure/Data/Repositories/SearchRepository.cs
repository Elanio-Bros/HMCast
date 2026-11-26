using System.Runtime.CompilerServices;
using Dapper;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Infrastructure.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ErsatzTV.Infrastructure.Data.Repositories;

public class SearchRepository(IDbContextFactory<TvContext> dbContextFactory) : ISearchRepository
{
    public async Task<Option<MediaItem>> GetItemToIndex(int id, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        var baseItem = await dbContext.MediaItems
            .AsNoTracking()
            .TagWithCallSite()
            .SingleOrDefaultAsync(mi => mi.Id == id, cancellationToken);

        if (baseItem is null)
        {
            return Option<MediaItem>.None;
        }

        switch (baseItem)
        {
            case Movie:
                return await dbContext.Movies
                    .AsNoTracking()
                    .TagWithCallSite()
                    .IncludeForSearch()
                    .AsSplitQuery()
                    .SingleOrDefaultAsync(mi => mi.Id == id, cancellationToken);
            case Episode:
                return await dbContext.Episodes
                    .AsNoTracking()
                    .TagWithCallSite()
                    .IncludeForSearch()
                    .AsSplitQuery()
                    .SingleOrDefaultAsync(mi => mi.Id == id, cancellationToken);
            case Season:
                return await dbContext.Seasons
                    .AsNoTracking()
                    .TagWithCallSite()
                    .IncludeForSearch()
                    .AsSplitQuery()
                    .SingleOrDefaultAsync(mi => mi.Id == id, cancellationToken);
            case Show:
                return await dbContext.Shows
                    .AsNoTracking()
                    .TagWithCallSite()
                    .IncludeForSearch()
                    .AsSplitQuery()
                    .SingleOrDefaultAsync(mi => mi.Id == id, cancellationToken);
            case MusicVideo:
                return await dbContext.MusicVideos
                    .AsNoTracking()
                    .TagWithCallSite()
                    .IncludeForSearch()
                    .AsSplitQuery()
                    .SingleOrDefaultAsync(mi => mi.Id == id, cancellationToken);
            case Artist:
                return await dbContext.Artists
                    .AsNoTracking()
                    .TagWithCallSite()
                    .IncludeForSearch()
                    .AsSplitQuery()
                    .SingleOrDefaultAsync(mi => mi.Id == id, cancellationToken);
            case OtherVideo:
                return await dbContext.OtherVideos
                    .AsNoTracking()
                    .TagWithCallSite()
                    .IncludeForSearch()
                    .AsSplitQuery()
                    .SingleOrDefaultAsync(mi => mi.Id == id, cancellationToken);
            case Song:
                return await dbContext.Songs
                    .AsNoTracking()
                    .TagWithCallSite()
                    .IncludeForSearch()
                    .AsSplitQuery()
                    .SingleOrDefaultAsync(mi => mi.Id == id, cancellationToken);
            case Image:
                return await dbContext.Images
                    .AsNoTracking()
                    .TagWithCallSite()
                    .IncludeForSearch()
                    .AsSplitQuery()
                    .SingleOrDefaultAsync(mi => mi.Id == id, cancellationToken);
            case RemoteStream:
                return await dbContext.RemoteStreams
                    .AsNoTracking()
                    .TagWithCallSite()
                    .IncludeForSearch()
                    .AsSplitQuery()
                    .SingleOrDefaultAsync(mi => mi.Id == id, cancellationToken);
        }

        return Option<MediaItem>.None;
    }

    public async Task<List<string>> GetLanguagesForShow(Show show)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync();
        return await dbContext.Connection.QueryAsync<string>(
            @"SELECT DISTINCT Language
                    FROM MediaStream
                    INNER JOIN MediaVersion MV ON MediaStream.MediaVersionId = MV.Id
                    INNER JOIN Episode E ON MV.EpisodeId = E.Id
                    INNER JOIN Season S ON E.SeasonId = S.Id
                    WHERE MediaStreamKind = 2 AND S.ShowId = @ShowId",
            new { ShowId = show.Id }).Map(result => result.ToList());
    }

    public async Task<List<string>> GetSubLanguagesForShow(Show show)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync();
        return await dbContext.Connection.QueryAsync<string>(
            @"SELECT DISTINCT Language
                    FROM MediaStream
                    INNER JOIN MediaVersion MV ON MediaStream.MediaVersionId = MV.Id
                    INNER JOIN Episode E ON MV.EpisodeId = E.Id
                    INNER JOIN Season S ON E.SeasonId = S.Id
                    WHERE MediaStreamKind = 3 AND S.ShowId = @ShowId",
            new { ShowId = show.Id }).Map(result => result.ToList());
    }

    public async Task<List<string>> GetLanguagesForSeason(Season season)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync();
        return await dbContext.Connection.QueryAsync<string>(
            @"SELECT DISTINCT Language
                    FROM MediaStream
                    INNER JOIN MediaVersion MV ON MediaStream.MediaVersionId = MV.Id
                    INNER JOIN Episode E ON MV.EpisodeId = E.Id
                    WHERE MediaStreamKind = 2 AND E.SeasonId = @SeasonId",
            new { SeasonId = season.Id }).Map(result => result.ToList());
    }

    public async Task<List<string>> GetSubLanguagesForSeason(Season season)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync();
        return await dbContext.Connection.QueryAsync<string>(
            @"SELECT DISTINCT Language
                    FROM MediaStream
                    INNER JOIN MediaVersion MV ON MediaStream.MediaVersionId = MV.Id
                    INNER JOIN Episode E ON MV.EpisodeId = E.Id
                    WHERE MediaStreamKind = 3 AND E.SeasonId = @SeasonId",
            new { SeasonId = season.Id }).Map(result => result.ToList());
    }

    public async Task<List<string>> GetLanguagesForArtist(Artist artist)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync();
        return await dbContext.Connection.QueryAsync<string>(
            @"SELECT DISTINCT Language
                    FROM MediaStream
                    INNER JOIN MediaVersion V ON MediaStream.MediaVersionId = V.Id
                    INNER JOIN MusicVideo MV ON V.MusicVideoId = MV.Id
                    INNER JOIN Artist A on MV.ArtistId = A.Id
                    WHERE MediaStreamKind = 2 AND A.Id = @ArtistId",
            new { ArtistId = artist.Id }).Map(result => result.ToList());
    }

    public async Task<List<string>> GetSubLanguagesForArtist(Artist artist)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync();
        return await dbContext.Connection.QueryAsync<string>(
            @"SELECT DISTINCT Language
                    FROM MediaStream
                    INNER JOIN MediaVersion V ON MediaStream.MediaVersionId = V.Id
                    INNER JOIN MusicVideo MV ON V.MusicVideoId = MV.Id
                    INNER JOIN Artist A on MV.ArtistId = A.Id
                    WHERE MediaStreamKind = 3 AND A.Id = @ArtistId",
            new { ArtistId = artist.Id }).Map(result => result.ToList());
    }

    public async IAsyncEnumerable<MediaItem> GetAllMediaItems(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var item in GetAllMovies(cancellationToken))
        {
            yield return item;
        }

        await foreach (var item in GetAllShows(cancellationToken))
        {
            yield return item;
        }

        await foreach (var item in GetAllSeasons(cancellationToken))
        {
            yield return item;
        }

        await foreach (var item in GetAllEpisodes(cancellationToken))
        {
            yield return item;
        }

        await foreach (var item in GetAllMusicVideos(cancellationToken))
        {
            yield return item;
        }

        await foreach (var item in GetAllArtists(cancellationToken))
        {
            yield return item;
        }

        await foreach (var item in GetAllOtherVideos(cancellationToken))
        {
            yield return item;
        }

        await foreach (var item in GetAllSongs(cancellationToken))
        {
            yield return item;
        }

        await foreach (var item in GetAllImages(cancellationToken))
        {
            yield return item;
        }

        await foreach (var item in GetAllRemoteStreams(cancellationToken))
        {
            yield return item;
        }
    }

    private async IAsyncEnumerable<Movie> GetAllMovies([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        ConfiguredCancelableAsyncEnumerable<Movie> movies = dbContext.Movies
            .AsNoTracking()
            .TagWithCallSite()
            .IncludeForSearch()
            .AsSplitQuery()
            .AsAsyncEnumerable()
            .WithCancellation(cancellationToken);

        await foreach (var movie in movies)
        {
            yield return movie;
        }
    }

    private async IAsyncEnumerable<Show> GetAllShows([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        ConfiguredCancelableAsyncEnumerable<Show> shows = dbContext.Shows
            .AsNoTracking()
            .TagWithCallSite()
            .IncludeForSearch()
            .AsSplitQuery()
            .AsAsyncEnumerable()
            .WithCancellation(cancellationToken);

        await foreach (var movie in shows)
        {
            yield return movie;
        }
    }

    private async IAsyncEnumerable<Season> GetAllSeasons([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        ConfiguredCancelableAsyncEnumerable<Season> seasons = dbContext.Seasons
            .AsNoTracking()
            .TagWithCallSite()
            .IncludeForSearch()
            .AsSplitQuery()
            .AsAsyncEnumerable()
            .WithCancellation(cancellationToken);

        await foreach (var movie in seasons)
        {
            yield return movie;
        }
    }

    private async IAsyncEnumerable<Episode> GetAllEpisodes([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        ConfiguredCancelableAsyncEnumerable<Episode> episodes = dbContext.Episodes
            .AsNoTracking()
            .TagWithCallSite()
            .IncludeForSearch()
            .AsSplitQuery()
            .AsAsyncEnumerable()
            .WithCancellation(cancellationToken);

        await foreach (var movie in episodes)
        {
            yield return movie;
        }
    }

    private async IAsyncEnumerable<MusicVideo> GetAllMusicVideos(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        ConfiguredCancelableAsyncEnumerable<MusicVideo> musicVideos = dbContext.MusicVideos
            .AsNoTracking()
            .TagWithCallSite()
            .IncludeForSearch()
            .AsSplitQuery()
            .AsAsyncEnumerable()
            .WithCancellation(cancellationToken);

        await foreach (var movie in musicVideos)
        {
            yield return movie;
        }
    }

    private async IAsyncEnumerable<Artist> GetAllArtists([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        ConfiguredCancelableAsyncEnumerable<Artist> artists = dbContext.Artists
            .AsNoTracking()
            .TagWithCallSite()
            .IncludeForSearch()
            .AsSplitQuery()
            .AsAsyncEnumerable()
            .WithCancellation(cancellationToken);

        await foreach (var movie in artists)
        {
            yield return movie;
        }
    }

    private async IAsyncEnumerable<OtherVideo> GetAllOtherVideos(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        ConfiguredCancelableAsyncEnumerable<OtherVideo> otherVideos = dbContext.OtherVideos
            .AsNoTracking()
            .TagWithCallSite()
            .IncludeForSearch()
            .AsSplitQuery()
            .AsAsyncEnumerable()
            .WithCancellation(cancellationToken);

        await foreach (var movie in otherVideos)
        {
            yield return movie;
        }
    }

    private async IAsyncEnumerable<Song> GetAllSongs([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        ConfiguredCancelableAsyncEnumerable<Song> songs = dbContext.Songs
            .AsNoTracking()
            .TagWithCallSite()
            .IncludeForSearch()
            .AsSplitQuery()
            .AsAsyncEnumerable()
            .WithCancellation(cancellationToken);

        await foreach (var movie in songs)
        {
            yield return movie;
        }
    }

    private async IAsyncEnumerable<Image> GetAllImages([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        ConfiguredCancelableAsyncEnumerable<Image> images = dbContext.Images
            .AsNoTracking()
            .TagWithCallSite()
            .IncludeForSearch()
            .AsSplitQuery()
            .AsAsyncEnumerable()
            .WithCancellation(cancellationToken);

        await foreach (var movie in images)
        {
            yield return movie;
        }
    }

    private async IAsyncEnumerable<RemoteStream> GetAllRemoteStreams(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        ConfiguredCancelableAsyncEnumerable<RemoteStream> remoteStreams = dbContext.RemoteStreams
            .AsNoTracking()
            .TagWithCallSite()
            .IncludeForSearch()
            .AsSplitQuery()
            .AsAsyncEnumerable()
            .WithCancellation(cancellationToken);

        await foreach (var movie in remoteStreams)
        {
            yield return movie;
        }
    }

    public async Task<List<Channel>> GetAllChannels(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Channels.AsNoTracking().ToListAsync(cancellationToken);
    }

    public async Task<List<FFmpegProfile>> GetAllFFmpegProfiles(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.FFmpegProfiles.AsNoTracking().ToListAsync(cancellationToken);
    }

    public async Task<List<Collection>> GetAllCollections(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Collections.AsNoTracking().ToListAsync(cancellationToken);
    }

    public async Task<List<SmartCollection>> GetAllSmartCollections(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.SmartCollections.AsNoTracking().ToListAsync(cancellationToken);
    }

    public async Task<List<(int Id, string Name)>> GetProgramScheduleIdsAndNames(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.ProgramSchedules
            .AsNoTracking()
            .Select(s => new ValueTuple<int, string>(s.Id, s.Name))
            .ToListAsync(cancellationToken);
    }

    public async Task<List<ArtistMetadata>> SearchArtists(string query, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.ArtistMetadata
            .AsNoTracking()
            .Where(a => EF.Functions.Like(a.Title, $"%{query}%"))
            .OrderBy(a => a.Title)
            .Take(10)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<Collection>> SearchCollections(string query, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Collections
            .AsNoTracking()
            .Where(c => EF.Functions.Like(c.Name, $"%{query}%"))
            .OrderBy(c => c.Name)
            .Take(10)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<SmartCollection>> SearchSmartCollections(string query, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.SmartCollections
            .AsNoTracking()
            .Where(sc => EF.Functions.Like(sc.Name, $"%{query}%"))
            .OrderBy(sc => sc.Name)
            .Take(10)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<MovieMetadata>> GetMovieMetadataByIds(
        IEnumerable<int> movieIds,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var ids = movieIds.ToHashSet();
        return await dbContext.MovieMetadata
            .TagWithCallSite()
            .AsNoTracking()
            .Where(mm => ids.Contains(mm.MovieId))
            .OrderBy(mm => mm.Title)
            .ThenBy(mm => mm.Year)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<ShowMetadata>> GetShowMetadataByIds(
        IEnumerable<int> showIds,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var ids = showIds.ToHashSet();
        return await dbContext.ShowMetadata
            .TagWithCallSite()
            .AsNoTracking()
            .Where(sm => ids.Contains(sm.ShowId))
            .OrderBy(sm => sm.Title)
            .ThenBy(sm => sm.Year)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<SeasonMetadata>> GetSeasonMetadataByIds(
        IEnumerable<int> seasonIds,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var ids = seasonIds.ToHashSet();
        return await dbContext.SeasonMetadata
            .TagWithCallSite()
            .AsNoTracking()
            .Include(s => s.Season)
            .ThenInclude(s => s.Show)
            .ThenInclude(s => s.ShowMetadata)
            .Where(sm => ids.Contains(sm.SeasonId))
            .ToListAsync(cancellationToken);
    }

    public async Task<List<ArtistMetadata>> GetArtistMetadataByIdsForCards(
        IEnumerable<int> artistIds,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var ids = artistIds.ToHashSet();
        return await dbContext.ArtistMetadata
            .AsNoTracking()
            .Filter(am => ids.Contains(am.ArtistId))
            .Include(am => am.Artist)
            .Include(am => am.Artwork)
            .OrderBy(am => am.SortTitle)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<ImageMetadata>> GetImageMetadataByIdsForCards(
        IEnumerable<int> imageIds,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var ids = imageIds.ToHashSet();
        return await dbContext.ImageMetadata
            .AsNoTracking()
            .Filter(im => ids.Contains(im.ImageId))
            .Include(im => im.Image)
            .Include(im => im.Artwork)
            .Include(im => im.Image)
            .ThenInclude(s => s.MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .OrderBy(im => im.SortTitle)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<MovieMetadata>> GetMovieMetadataByIdsForCards(
        IEnumerable<int> movieIds,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var ids = movieIds.ToHashSet();
        return await dbContext.MovieMetadata
            .AsNoTracking()
            .Filter(mm => ids.Contains(mm.MovieId))
            .Include(mm => mm.Artwork)
            .Include(mm => mm.Movie)
            .ThenInclude(m => m.MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .OrderBy(mm => mm.SortTitle)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<MusicVideoMetadata>> GetMusicVideoMetadataByIdsForCards(
        IEnumerable<int> musicVideoIds,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var ids = musicVideoIds.ToHashSet();
        return await dbContext.MusicVideoMetadata
            .AsNoTracking()
            .Filter(mvm => ids.Contains(mvm.MusicVideoId))
            .Include(mvm => mvm.MusicVideo)
            .ThenInclude(mv => mv.Artist)
            .ThenInclude(a => a.ArtistMetadata)
            .Include(mvm => mvm.MusicVideo)
            .ThenInclude(e => e.MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(mvm => mvm.Artwork)
            .OrderBy(mvm => mvm.SortTitle)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<OtherVideoMetadata>> GetOtherVideoMetadataByIdsForCards(
        IEnumerable<int> otherVideoIds,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var ids = otherVideoIds.ToHashSet();
        return await dbContext.OtherVideoMetadata
            .AsNoTracking()
            .Filter(ovm => ids.Contains(ovm.OtherVideoId))
            .Include(ovm => ovm.OtherVideo)
            .Include(ovm => ovm.Artwork)
            .Include(ovm => ovm.OtherVideo)
            .ThenInclude(ov => ov.MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .OrderBy(ovm => ovm.SortTitle)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<RemoteStreamMetadata>> GetRemoteStreamMetadataByIdsForCards(
        IEnumerable<int> remoteStreamIds,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var ids = remoteStreamIds.ToHashSet();
        return await dbContext.RemoteStreamMetadata
            .AsNoTracking()
            .Filter(im => ids.Contains(im.RemoteStreamId))
            .Include(im => im.RemoteStream)
            .Include(im => im.Artwork)
            .Include(im => im.RemoteStream)
            .ThenInclude(s => s.MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .OrderBy(im => im.SortTitle)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<SeasonMetadata>> GetSeasonMetadataByIdsForCards(
        IEnumerable<int> seasonIds,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var ids = seasonIds.ToHashSet();
        return await dbContext.SeasonMetadata
            .AsNoTracking()
            .Filter(s => ids.Contains(s.SeasonId))
            .Include(s => s.Season.Show)
            .ThenInclude(s => s.ShowMetadata)
            .Include(sm => sm.Artwork)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<ShowMetadata>> GetShowMetadataByIdsForCards(
        IEnumerable<int> showIds,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var ids = showIds.ToHashSet();
        return await dbContext.ShowMetadata
            .AsNoTracking()
            .Filter(sm => ids.Contains(sm.ShowId))
            .Include(sm => sm.Artwork)
            .Include(sm => sm.Show)
            .OrderBy(sm => sm.SortTitle)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<SongMetadata>> GetSongMetadataByIdsForCards(
        IEnumerable<int> songIds,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var ids = songIds.ToHashSet();
        return await dbContext.SongMetadata
            .AsNoTracking()
            .Filter(ovm => ids.Contains(ovm.SongId))
            .Include(ovm => ovm.Song)
            .Include(ovm => ovm.Artwork)
            .Include(sm => sm.Song)
            .ThenInclude(s => s.MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .OrderBy(ovm => ovm.SortTitle)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<EpisodeMetadata>> GetEpisodeMetadataByIdsForCards(
        IEnumerable<int> episodeIds,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var ids = episodeIds.ToHashSet();
        return await dbContext.EpisodeMetadata
            .AsNoTracking()
            .Filter(em => ids.Contains(em.EpisodeId))
            .Include(em => em.Artwork)
            .Include(em => em.Directors)
            .Include(em => em.Writers)
            .Include(em => em.Episode)
            .ThenInclude(e => e.Season)
            .ThenInclude(s => s.SeasonMetadata)
            .ThenInclude(sm => sm.Artwork)
            .Include(em => em.Episode)
            .ThenInclude(e => e.Season)
            .ThenInclude(s => s.Show)
            .ThenInclude(s => s.ShowMetadata)
            .ThenInclude(sm => sm.Artwork)
            .Include(em => em.Episode)
            .ThenInclude(e => e.MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .OrderBy(em => em.SortTitle)
            .ToListAsync(cancellationToken);
    }

    public async Task<Option<Episode>> GetEpisodeForFallbackCard(int episodeId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Episodes
            .AsNoTracking()
            .Include(e => e.MediaVersions)
            .ThenInclude(e => e.MediaFiles)
            .Include(e => e.Season)
            .ThenInclude(s => s.SeasonMetadata)
            .ThenInclude(sm => sm.Artwork)
            .Include(e => e.Season)
            .ThenInclude(s => s.Show)
            .ThenInclude(s => s.ShowMetadata)
            .ThenInclude(sm => sm.Artwork)
            .SelectOneAsync(e => e.Id, e => e.Id == episodeId, cancellationToken);
    }
}
