using ErsatzTV.Core.Domain;

namespace ErsatzTV.Core.Interfaces.Repositories;

public sealed record ChannelGuideListEntry(string Number, string Name, string Categories, string ArtworkPath);

public sealed record BroadcastDashboardData(
    int ActiveChannels,
    int TotalChannels,
    int ActivePlayouts,
    int PreCacheChannels,
    double TotalLibraryHours,
    List<BroadcastDashboardChannelData> Channels);

public sealed record BroadcastDashboardChannelData(
    Channel Channel,
    PlayoutItem CurrentItem,
    PlayoutItem NextItem);

public sealed record FallbackMediaItemEntry(
    int Id,
    string KindLabel,
    string Title,
    int? Year,
    string ShowTitle,
    int SeasonNumber,
    int EpisodeNumber,
    string Path);

public interface IChannelRepository
{
    Task<Option<Channel>> GetChannel(int id);
    Task<Option<Channel>> GetByNumber(string number);
    Task<List<Channel>> GetAll(CancellationToken cancellationToken);
    Task<List<string>> GetAllNumbers(CancellationToken cancellationToken);
    Task<int> CountByFFmpegProfileId(int ffmpegProfileId, CancellationToken cancellationToken);
    Task<List<string>> GetNumbersByFFmpegProfileId(int ffmpegProfileId, CancellationToken cancellationToken);
    Task<bool> ExistsByNumber(string number, CancellationToken cancellationToken);
    Task<Option<int>> GetIdByNumber(string number, CancellationToken cancellationToken);
    Task<Option<Channel>> GetForUpdate(int id, CancellationToken cancellationToken);
    Task<int> Create(Channel channel, CancellationToken cancellationToken);
    Task Update(Channel channel, CancellationToken cancellationToken);
    Task Delete(int id, CancellationToken cancellationToken);
    Task<Option<Channel>> GetByNumberWithMirror(string number, CancellationToken cancellationToken);
    Task<Option<Channel>> GetByNumberWithProfile(string number, CancellationToken cancellationToken);
    Task<List<string>> GetHiddenChannelNumbers(CancellationToken cancellationToken);
    Task<List<ChannelGuideListEntry>> GetChannelGuideList(CancellationToken cancellationToken);
    Task<BroadcastDashboardData> GetBroadcastDashboardData(DateTime utcNow, CancellationToken cancellationToken);
    Task<List<FallbackMediaItemEntry>> GetFallbackMediaItems(CancellationToken cancellationToken);
    Task<string> GetPlaylistName(int id, CancellationToken cancellationToken);
    Task<string> GetLibraryName(int id, CancellationToken cancellationToken);
    Task<string> GetCollectionName(int id, CancellationToken cancellationToken);
    Task<string> GetMediaItemTitle(int mediaItemId, CancellationToken cancellationToken);
    Task<Option<Channel>> GetWithPlayouts(int id, CancellationToken cancellationToken);
    Task<Option<Channel>> GetByNumberWithPlayouts(string number, CancellationToken cancellationToken);
    Task<Option<Channel>> GetByNumberWithPlayoutsAndCalendarRules(string number, CancellationToken cancellationToken);
    Task<List<string>> GetMirrorChannelNumbers(int sourceChannelId, CancellationToken cancellationToken);
    Task<List<string>> GetNumbersByIds(IEnumerable<int> ids, CancellationToken cancellationToken);
    Task<Dictionary<int, string>> GetPlaylistNames(IEnumerable<int> ids, CancellationToken cancellationToken);
    Task<Dictionary<int, string>> GetLibraryNames(IEnumerable<int> ids, CancellationToken cancellationToken);
    Task<Dictionary<int, string>> GetCollectionNames(IEnumerable<int> ids, CancellationToken cancellationToken);
    Task<Option<Channel>> GetForSyncNextPlayout(string channelNumber, CancellationToken cancellationToken);
}
