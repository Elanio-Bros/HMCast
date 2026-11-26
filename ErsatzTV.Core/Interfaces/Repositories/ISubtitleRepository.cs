using ErsatzTV.Core.Domain;

namespace ErsatzTV.Core.Interfaces.Repositories;

public interface ISubtitleRepository
{
    Task<Option<Subtitle>> GetById(int id, CancellationToken cancellationToken);
    Task<Option<int>> GetPlexMediaSourceIdForSubtitle(int subtitleId);
    Task<Option<string>> GetJellyfinItemIdForSubtitle(int subtitleId);
    Task<Option<string>> GetEmbyItemIdForSubtitle(int subtitleId);
    Task<Option<string>> GetShowTitle(int showId, CancellationToken cancellationToken);
    Task<List<int>> GetShowEpisodeIdsWithPendingSubtitles(int showId);
    Task<List<int>> GetMediaItemIdsWithTextSubtitles(List<int> mediaItemIds, CancellationToken cancellationToken);
    Task<Option<MediaItem>> GetMediaItemWithSubtitles(int mediaItemId, CancellationToken cancellationToken);
    Task<Option<int>> GetPlexMediaSourceIdForLibraryPath(int libraryPathId);
    Task MarkSubtitleExtracted(int subtitleId, string path);
    Task<Option<int>> GetPlayoutIdWithSubtitlesEnabled(int playoutId, CancellationToken cancellationToken);
    Task<List<int>> GetAllPlayoutIdsWithSubtitlesEnabled(CancellationToken cancellationToken);
    Task<List<PlayoutItem>> GetPlayoutItemsInWindow(
        List<int> playoutIds,
        DateTime now,
        DateTime until,
        CancellationToken cancellationToken);
    Task<List<string>> GetChannelNumbersForPlayouts(List<int> playoutIds, CancellationToken cancellationToken);
}
