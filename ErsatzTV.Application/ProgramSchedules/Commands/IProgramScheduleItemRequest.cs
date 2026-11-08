using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Scheduling;

namespace ErsatzTV.Application.ProgramSchedules;

public interface IProgramScheduleItemRequest
{
    StartType StartType { get; }
    TimeSpan? StartTime { get; }
    FixedStartTimeBehavior? FixedStartTimeBehavior { get; }
    CollectionType CollectionType { get; }
    int? CollectionId { get; }
    int? SmartCollectionId { get; }
    int? MediaItemId { get; }
    int? PlaylistId { get; }
    string SearchTitle { get; }
    string SearchQuery { get; }
    PlayoutMode PlayoutMode { get; }
    PlaybackOrder PlaybackOrder { get; }
    MarathonGroupBy MarathonGroupBy { get; }
    bool MarathonShuffleGroups { get; }
    bool MarathonShuffleItems { get; }
    FillWithGroupMode FillWithGroupMode { get; }
    string MultipleCount { get; }
    int? Count { get; }
    bool IsRerun { get; }
    int? RerunWindowDays { get; }
    string CustomTitle { get; }
    GuideMode GuideMode { get; }
    string PreferredAudioLanguageCode { get; }
    string PreferredAudioTitle { get; }
    string PreferredSubtitleLanguageCode { get; }
    ChannelSubtitleMode? SubtitleMode { get; }
    ScheduleItemDurationMode DurationMode { get; }
    TimeSpan? TargetDuration { get; }
    bool RespectMediaSkipChapters { get; }
    bool FillCommercialGapsWithFillers { get; }
    int? ScreenLayoutId { get; }
    List<ReplaceProgramScheduleItemCommercial> Commercials { get; }
}
