using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Scheduling;

namespace ErsatzTV.Core.Interfaces.Repositories;

public sealed record FuturePlayoutItemEntry(PlayoutItem Item, PlayoutGap Gap);

public sealed record FuturePlayoutItemsPage(int TotalCount, List<FuturePlayoutItemEntry> Entries);

public sealed record PlayoutBuildInfo(DateTimeOffset? CompletedAt, string ChannelNumber, int ChannelId);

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
    Task<List<(DateTime Start, DateTime Finish)>> GetPlayoutItemTimes(
        int playoutId,
        CancellationToken cancellationToken);
    Task<Option<Channel>> GetChannelByPlayoutId(int playoutId, CancellationToken cancellationToken);
    Task<FuturePlayoutItemsPage> GetFuturePlayoutItems(
        int playoutId,
        bool showFiller,
        DateTime utcNow,
        int pageNum,
        int pageSize,
        CancellationToken cancellationToken);
    Task<(int Count, List<Playout> Items)> GetPaged(
        string query,
        int pageNum,
        int pageSize,
        CancellationToken cancellationToken);
    Task<List<ProgramScheduleAlternate>> GetAlternateSchedules(
        int playoutId,
        CancellationToken cancellationToken);
    Task<Option<ProgramSchedule>> GetDefaultProgramSchedule(int playoutId, CancellationToken cancellationToken);
    Task<Option<Playout>> GetByIdWithChannelAndSchedule(int playoutId, CancellationToken cancellationToken);
    Task<Option<int>> GetIdByChannelNumber(string channelNumber, CancellationToken cancellationToken);
    Task<int> GetWarningsCount(CancellationToken cancellationToken);
    Task<Option<Playout>> GetByIdWithChannelAndCalendarRules(int playoutId, CancellationToken cancellationToken);
    Task<List<Playout>> GetActivePlayoutsByChannelId(
        int channelId,
        int? excludePlayoutId,
        CancellationToken cancellationToken);
    Task<List<int>> GetEnabledSiblingPlayoutIds(
        int channelId,
        int excludePlayoutId,
        CancellationToken cancellationToken);
    Task<int> Create(Playout playout, CancellationToken cancellationToken);
    Task Delete(int playoutId, CancellationToken cancellationToken);
    Task<bool> UpdateScheduleFile(int playoutId, string scheduleFile, CancellationToken cancellationToken);
    Task UpdateDailyRebuildTime(
        int playoutId,
        TimeSpan? dailyRebuildTime,
        CancellationToken cancellationToken);
    Task<Option<Playout>> GetByChannelNumberWithChannelAndItems(
        string channelNumber,
        CancellationToken cancellationToken);
    Task UpdateOnDemandCheckpoint(
        int playoutId,
        DateTimeOffset checkpoint,
        CancellationToken cancellationToken);
    Task<Option<Playout>> GetByIdForUpdateEnabledStatus(int playoutId, CancellationToken cancellationToken);
    Task UpdateIsEnabled(int playoutId, bool isEnabled, CancellationToken cancellationToken);
    Task<Option<Playout>> GetByIdWithCalendarRulesAndSchedule(
        int playoutId,
        CancellationToken cancellationToken);
    Task ClearPlayoutDataForChannelChange(int playoutId, CancellationToken cancellationToken);
    Task UpdateUniversalPlayout(
        Playout playout,
        List<PlayoutCalendarRule> calendarRules,
        CancellationToken cancellationToken);
    Task<Option<Playout>> GetByIdWithScheduleAndAlternates(int playoutId, CancellationToken cancellationToken);
    Task<Option<PlayoutItem>> GetLastPlayoutItem(int playoutId, CancellationToken cancellationToken);
    Task ReplaceAlternateSchedules(
        int playoutId,
        int programScheduleId,
        List<ProgramScheduleAlternate> toAdd,
        List<ProgramScheduleAlternate> toUpdate,
        List<int> toRemoveIds,
        CancellationToken cancellationToken);
    Task<List<Playout>> GetAll(CancellationToken cancellationToken);
    Task<Option<PlayoutBuildInfo>> GetBuildInfo(int playoutId, CancellationToken cancellationToken);
    Task<Option<Playout>> GetPlayoutForBuild(int playoutId, CancellationToken cancellationToken);
    Task<PlayoutReferenceData> GetReferenceData(int playoutId, CancellationToken cancellationToken);
    Task ClearBuildStatus(int playoutId, CancellationToken cancellationToken);
    Task AddBuildStatus(PlayoutBuildStatus buildStatus, CancellationToken cancellationToken);
    Task<int> ApplyBuildResult(
        Playout playout,
        PlayoutBuildResult result,
        TimeSpan maxPlayoutOffset,
        CancellationToken cancellationToken);
    Task<List<Playout>> GetEnabledPlayoutsForNextPlayout(
        string channelNumber,
        CancellationToken cancellationToken);
    Task<List<PlayoutItem>> GetPlayoutItemsForNextPlayoutByChannel(
        string channelNumber,
        CancellationToken cancellationToken);
    Task<int> GetDaysToBuildByChannelNumber(string channelNumber, CancellationToken cancellationToken);
    Task ErasePlayoutHistory(int playoutId, CancellationToken cancellationToken);
    Task ErasePlayoutItems(int playoutId, CancellationToken cancellationToken);
}
