using System.ComponentModel;
using System.Runtime.CompilerServices;
using ErsatzTV.Annotations;
using ErsatzTV.Application.Commercials;
using ErsatzTV.Application.MediaCollections;
using ErsatzTV.Application.MediaItems;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Scheduling;

namespace ErsatzTV.ViewModels;

public class ProgramScheduleItemEditViewModel : INotifyPropertyChanged
{
    private CollectionType _collectionType;
    private FixedStartTimeBehavior? _fixedStartTimeBehavior;
    private PlaybackOrder _playbackOrder;
    private TimeSpan? _startTime;
    private TimeSpan? _targetDuration;

    public int Id { get; set; }
    public int Index { get; set; }
    public StartType StartType { get; set; }

    public TimeSpan? StartTime
    {
        get => StartType == StartType.Fixed ? _startTime : null;
        set => _startTime = value;
    }

    public FixedStartTimeBehavior? FixedStartTimeBehavior
    {
        get => StartType == StartType.Fixed ? _fixedStartTimeBehavior : null;
        set => _fixedStartTimeBehavior = value;
    }

    public FillWithGroupMode FillWithGroupMode { get; set; }

    public bool CanFillWithGroups =>
        PlaybackOrder is not PlaybackOrder.ShuffleInOrder
        && CollectionType is CollectionType.Collection
            or CollectionType.SmartCollection;

    public PlayoutMode PlayoutMode { get; set; }

    public CollectionType CollectionType
    {
        get => _collectionType;
        set
        {
            if (_collectionType != value)
            {
                _collectionType = value;

                Collection = null;
                MediaItem = null;
                SmartCollection = null;
                SearchTitle = null;
                SearchQuery = null;

                if (_collectionType is CollectionType.Playlist)
                {
                    PlaybackOrder = PlaybackOrder.None;
                }

                OnPropertyChanged(nameof(Collection));
                OnPropertyChanged(nameof(MediaItem));
                OnPropertyChanged(nameof(SmartCollection));
                OnPropertyChanged(nameof(SearchTitle));
                OnPropertyChanged(nameof(SearchQuery));
                OnPropertyChanged(nameof(PlaybackOrder));
            }
        }
    }

    public MediaCollectionViewModel Collection { get; set; }
    public SmartCollectionViewModel SmartCollection { get; set; }
    public NamedMediaItemViewModel MediaItem { get; set; }
    public PlaylistViewModel Playlist { get; set; }
    public string SearchTitle { get; set; }
    public string SearchQuery { get; set; }
    public string PreferredAudioLanguageCode { get; set; }
    public string PreferredAudioTitle { get; set; }
    public string PreferredSubtitleLanguageCode { get; set; }
    public ChannelSubtitleMode? SubtitleMode { get; set; }

    public string CollectionName => CollectionType switch
    {
        CollectionType.Collection => Collection?.Name,
        CollectionType.TelevisionShow => MediaItem?.Name,
        CollectionType.TelevisionSeason => MediaItem?.Name,
        CollectionType.Artist => MediaItem?.Name,
        CollectionType.SmartCollection => SmartCollection?.Name,
        CollectionType.Playlist => Playlist?.Name,
        CollectionType.SearchQuery => string.IsNullOrWhiteSpace(SearchTitle) ? SearchQuery : SearchTitle,
        _ => string.Empty
    };

    public PlaybackOrder PlaybackOrder
    {
        get => _playbackOrder;
        set
        {
            if (value == _playbackOrder)
            {
                return;
            }

            _playbackOrder = value;

            if (_playbackOrder is not PlaybackOrder.Marathon)
            {
                MarathonGroupBy = MarathonGroupBy.None;
                MarathonShuffleItems = false;
            }

            OnPropertyChanged();
            OnPropertyChanged(nameof(CanFillWithGroups));
        }
    }

    public MarathonGroupBy MarathonGroupBy { get; set; }

    public bool MarathonShuffleGroups { get; set; }

    public bool MarathonShuffleItems { get; set; }

    public int? Count { get; set; }

    public bool IsRerun { get; set; }

    public int? RerunWindowDays { get; set; }

    public string CustomTitle { get; set; }

    public GuideMode GuideMode { get; set; }
    public FixedStartTimeBehavior DurationBehavior { get; set; } = ErsatzTV.Core.Scheduling.FixedStartTimeBehavior.WaitUntilNext;
    public bool RespectMediaSkipChapters { get; set; } = true;
    public ScheduleItemDurationMode DurationMode { get; set; } = ScheduleItemDurationMode.ContentDriven;

    public TimeSpan? TargetDuration
    {
        get => DurationMode == ScheduleItemDurationMode.FixedTimeBlock ? _targetDuration : null;
        set => _targetDuration = value;
    }

    public int TargetDurationHours
    {
        get => _targetDuration?.Hours ?? 0;
        set
        {
            _targetDuration = TimeSpan.FromHours(value) + TimeSpan.FromMinutes(_targetDuration?.Minutes ?? 0);
            OnPropertyChanged(nameof(TargetDuration));
            OnPropertyChanged(nameof(TargetDurationHours));
        }
    }

    public int TargetDurationMinutes
    {
        get => _targetDuration?.Minutes ?? 0;
        set
        {
            _targetDuration = TimeSpan.FromHours(_targetDuration?.Hours ?? 0) + TimeSpan.FromMinutes(value);
            OnPropertyChanged(nameof(TargetDuration));
            OnPropertyChanged(nameof(TargetDurationMinutes));
        }
    }

    public bool FillCommercialGapsWithFillers { get; set; } = true;
    public int? ScreenLayoutId { get; set; }
    public string ScreenLayoutName { get; set; }
    public List<ItemCommercialEditModel> Commercials { get; set; } = [];

    public event PropertyChangedEventHandler PropertyChanged;

    [NotifyPropertyChangedInvocator]
    protected virtual void OnPropertyChanged(
        [CallerMemberName]
        string propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
