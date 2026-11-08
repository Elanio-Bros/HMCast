using ErsatzTV.Application.Commercials;
using ErsatzTV.Application.MediaCollections;
using ErsatzTV.Application.MediaItems;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Scheduling;

namespace ErsatzTV.Application.ProgramSchedules;

public record ProgramScheduleItemViewModel(
    int Id,
    int Index,
    StartType StartType,
    TimeSpan? StartTime,
    FixedStartTimeBehavior? FixedStartTimeBehavior,
    PlayoutMode PlayoutMode,
    CollectionType CollectionType,
    MediaCollectionViewModel Collection,
    SmartCollectionViewModel SmartCollection,
    PlaylistViewModel Playlist,
    NamedMediaItemViewModel MediaItem,
    string SearchTitle,
    string SearchQuery,
    PlaybackOrder PlaybackOrder,
    MarathonGroupBy MarathonGroupBy,
    bool MarathonShuffleGroups,
    bool MarathonShuffleItems,
    FillWithGroupMode FillWithGroupMode,
    string CustomTitle,
    GuideMode GuideMode,
    string PreferredAudioLanguageCode,
    string PreferredAudioTitle,
    string PreferredSubtitleLanguageCode,
    ChannelSubtitleMode? SubtitleMode,
    int? Count = null,
    bool IsRerun = false,
    int? RerunWindowDays = null)
{
    public ScheduleItemDurationMode DurationMode { get; init; } = ScheduleItemDurationMode.ContentDriven;
    public TimeSpan? TargetDuration { get; init; }
    public bool RespectMediaSkipChapters { get; init; } = true;
    public bool FillCommercialGapsWithFillers { get; init; } = true;
    public int? ScreenLayoutId { get; init; }
    public string ScreenLayoutName { get; init; }
    public List<ItemCommercialViewModel> Commercials { get; init; } = new();

    public string Name => CollectionType switch
    {
        CollectionType.Collection => Collection?.Name,
        CollectionType.TelevisionShow =>
            MediaItem?.Name,
        CollectionType.TelevisionSeason =>
            MediaItem?.Name,
        CollectionType.Artist =>
            MediaItem?.Name,
        CollectionType.SmartCollection =>
            SmartCollection?.Name,
        CollectionType.SearchQuery =>
            string.IsNullOrWhiteSpace(SearchTitle) ? SearchQuery : SearchTitle,
        CollectionType.Playlist =>
            Playlist?.Name,
        _ => string.Empty
    };
}
