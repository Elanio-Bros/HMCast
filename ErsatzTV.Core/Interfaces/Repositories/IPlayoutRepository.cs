using ErsatzTV.Core.Domain;

namespace ErsatzTV.Core.Interfaces.Repositories;

public interface IPlayoutRepository
{
    Task<List<int>> GetAllPlayoutIdsOrderedByChannelNumber(CancellationToken cancellationToken);
    Task<Option<Playout>> GetFirstByChannelId(int channelId, CancellationToken cancellationToken);
    Task<Option<Playout>> GetByIdWithChannel(int playoutId, CancellationToken cancellationToken);
    Task<List<Playout>> GetPlayoutsForXmltv(string channelNumber, CancellationToken cancellationToken);
    Task<List<Playout>> GetPlayoutsForFramerate(string channelNumber, CancellationToken cancellationToken);
    Task<List<Playout>> GetPlayoutsByChannelIdForTimeline(int channelId, CancellationToken cancellationToken);
    Task<List<PlayoutItem>> GetPlayoutItemsInWindow(
        List<int> playoutIds,
        DateTime fromUtc,
        DateTime toUtc,
        CancellationToken cancellationToken);
    Task<DateTime?> GetMaxPlayoutItemFinishUtc(List<int> playoutIds, CancellationToken cancellationToken);
    Task<List<Playout>> GetEnabledPlayoutsByChannelNumber(string channelNumber, CancellationToken cancellationToken);
    Task<List<PlayoutItem>> GetPlayoutItems(int playoutId, CancellationToken cancellationToken);
    Task<Option<PlayoutItem>> GetPlayoutItemForNextPlayout(
        int playoutItemId,
        string channelNumber,
        CancellationToken cancellationToken);
    Task<Option<PlayoutItem>> GetPlayoutItemForMusicVideoCredits(
        int playoutItemId,
        CancellationToken cancellationToken);
}
