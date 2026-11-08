using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Scheduling;

namespace ErsatzTV.Application.ProgramSchedules;

public record AddProgramScheduleItem(
    int ProgramScheduleId,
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
    List<ReplaceProgramScheduleItemCommercial> Commercials = null) : IRequest<Either<BaseError, ProgramScheduleItemViewModel>>,
    IProgramScheduleItemRequest
{
    public static AddProgramScheduleItem ForMediaItem(int scheduleId, CollectionType collectionType, int mediaItemId)
        => new(
            scheduleId,
            StartType.Dynamic,
            StartTime: null,
            FixedStartTimeBehavior: null,
            PlayoutMode.One,
            collectionType,
            CollectionId: null,
            SmartCollectionId: null,
            MediaItemId: mediaItemId,
            PlaylistId: null,
            SearchTitle: null,
            SearchQuery: null,
            PlaybackOrder.Shuffle,
            MarathonGroupBy.None,
            MarathonShuffleGroups: false,
            MarathonShuffleItems: false,
            FillWithGroupMode.None,
            MultipleCount: null,
            Count: 1);
}
