using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Scheduling;

namespace ErsatzTV.Application.ProgramSchedules;

public record ReplaceProgramScheduleItem(
    int Index,
    StartType StartType,
    TimeSpan? StartTime,
    FixedStartTimeBehavior? FixedStartTimeBehavior,
    PlayoutMode PlayoutMode,
    CollectionType CollectionType,
    int? CollectionId,
    int? SmartCollectionId,
    int? MediaItemId,
    int? PlaylistId,
    string SearchTitle,
    string SearchQuery,
    PlaybackOrder PlaybackOrder,
    MarathonGroupBy MarathonGroupBy,
    bool MarathonShuffleGroups,
    bool MarathonShuffleItems,
    FillWithGroupMode FillWithGroupMode,
    string MultipleCount,
    int? Count = null,
    bool IsRerun = false,
    int? RerunWindowDays = null,
    string CustomTitle = null,
    GuideMode GuideMode = GuideMode.Normal,
    string PreferredAudioLanguageCode = null,
    string PreferredAudioTitle = null,
    string PreferredSubtitleLanguageCode = null,
    ChannelSubtitleMode? SubtitleMode = null,
    ScheduleItemDurationMode DurationMode = ScheduleItemDurationMode.ContentDriven,
    TimeSpan? TargetDuration = null,
    bool RespectMediaSkipChapters = true,
    bool FillCommercialGapsWithFillers = true,
    int? ScreenLayoutId = null,
    List<ReplaceProgramScheduleItemCommercial> Commercials = null) : IProgramScheduleItemRequest;

public record ReplaceProgramScheduleItemCommercial(
    int CommercialPresetId,
    CommercialBreakPlacement Placement);

public record ReplaceProgramScheduleItems(int ProgramScheduleId, List<ReplaceProgramScheduleItem> Items) : IRequest<
    Either<BaseError, IEnumerable<ProgramScheduleItemViewModel>>>;
