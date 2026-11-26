using ErsatzTV.Core.Domain;

namespace ErsatzTV.Core.Interfaces.Repositories;

public interface ITroubleshootingRepository
{
    Task<Option<MediaItem>> GetMediaItemForTroubleshooting(int mediaItemId, CancellationToken cancellationToken);
    Task<Option<int>> GetPlexMediaSourceIdForLibraryPath(int libraryPathId);
    Task<string> GetCollectionName(int collectionId, CancellationToken cancellationToken);
    Task<string> GetSmartCollectionName(int smartCollectionId, CancellationToken cancellationToken);
    Task<Option<MediaItem>> GetMediaItemForPlayoutHistory(int mediaItemId, CancellationToken cancellationToken);
    Task<List<Channel>> GetAllChannels(CancellationToken cancellationToken);
    Task<List<FFmpegProfile>> GetAllFFmpegProfilesWithResolution(CancellationToken cancellationToken);
    Task<Option<MediaItem>> GetMediaItemWithSubtitles(int mediaItemId, CancellationToken cancellationToken);
    Task<Option<Channel>> GetChannelById(int channelId, CancellationToken cancellationToken);
    Task<Channel> GetChannelWithArtwork(int channelId, CancellationToken cancellationToken);
    Task<List<PlayoutItem>> GetPlayoutItemsInWindow(
        int channelId,
        DateTime windowStart,
        DateTime windowFinish,
        CancellationToken cancellationToken);
    Task<Option<FFmpegProfile>> GetFFmpegProfileWithResolution(int ffmpegProfileId, CancellationToken cancellationToken);
}
