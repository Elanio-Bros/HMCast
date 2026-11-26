using ErsatzTV.Core.Domain;

namespace ErsatzTV.Core.Interfaces.Repositories;

public interface ISearchRepository
{
    Task<Option<MediaItem>> GetItemToIndex(int id, CancellationToken cancellationToken);
    Task<List<string>> GetLanguagesForShow(Show show);
    Task<List<string>> GetSubLanguagesForShow(Show show);
    Task<List<string>> GetLanguagesForSeason(Season season);
    Task<List<string>> GetSubLanguagesForSeason(Season season);
    Task<List<string>> GetLanguagesForArtist(Artist artist);
    Task<List<string>> GetSubLanguagesForArtist(Artist artist);
    IAsyncEnumerable<MediaItem> GetAllMediaItems(CancellationToken cancellationToken);
    Task<List<Channel>> GetAllChannels(CancellationToken cancellationToken);
    Task<List<FFmpegProfile>> GetAllFFmpegProfiles(CancellationToken cancellationToken);
    Task<List<Collection>> GetAllCollections(CancellationToken cancellationToken);
    Task<List<SmartCollection>> GetAllSmartCollections(CancellationToken cancellationToken);
    Task<List<(int Id, string Name)>> GetProgramScheduleIdsAndNames(CancellationToken cancellationToken);
    Task<List<ArtistMetadata>> SearchArtists(string query, CancellationToken cancellationToken);
    Task<List<Collection>> SearchCollections(string query, CancellationToken cancellationToken);
    Task<List<SmartCollection>> SearchSmartCollections(string query, CancellationToken cancellationToken);
    Task<List<MovieMetadata>> GetMovieMetadataByIds(IEnumerable<int> movieIds, CancellationToken cancellationToken);
    Task<List<ShowMetadata>> GetShowMetadataByIds(IEnumerable<int> showIds, CancellationToken cancellationToken);
    Task<List<SeasonMetadata>> GetSeasonMetadataByIds(IEnumerable<int> seasonIds, CancellationToken cancellationToken);
    Task<List<ArtistMetadata>> GetArtistMetadataByIdsForCards(IEnumerable<int> artistIds, CancellationToken cancellationToken);
    Task<List<ImageMetadata>> GetImageMetadataByIdsForCards(IEnumerable<int> imageIds, CancellationToken cancellationToken);
    Task<List<MovieMetadata>> GetMovieMetadataByIdsForCards(IEnumerable<int> movieIds, CancellationToken cancellationToken);
    Task<List<MusicVideoMetadata>> GetMusicVideoMetadataByIdsForCards(IEnumerable<int> musicVideoIds, CancellationToken cancellationToken);
    Task<List<OtherVideoMetadata>> GetOtherVideoMetadataByIdsForCards(IEnumerable<int> otherVideoIds, CancellationToken cancellationToken);
    Task<List<RemoteStreamMetadata>> GetRemoteStreamMetadataByIdsForCards(IEnumerable<int> remoteStreamIds, CancellationToken cancellationToken);
    Task<List<SeasonMetadata>> GetSeasonMetadataByIdsForCards(IEnumerable<int> seasonIds, CancellationToken cancellationToken);
    Task<List<ShowMetadata>> GetShowMetadataByIdsForCards(IEnumerable<int> showIds, CancellationToken cancellationToken);
    Task<List<SongMetadata>> GetSongMetadataByIdsForCards(IEnumerable<int> songIds, CancellationToken cancellationToken);
    Task<List<EpisodeMetadata>> GetEpisodeMetadataByIdsForCards(IEnumerable<int> episodeIds, CancellationToken cancellationToken);
    Task<Option<Episode>> GetEpisodeForFallbackCard(int episodeId, CancellationToken cancellationToken);
}
