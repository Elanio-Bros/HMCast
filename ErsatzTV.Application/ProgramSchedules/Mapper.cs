using ErsatzTV.Core.Domain;

namespace ErsatzTV.Application.ProgramSchedules;

internal static class Mapper
{
    internal static ProgramScheduleViewModel ProjectToViewModel(ProgramSchedule programSchedule) =>
        new(
            programSchedule.Id,
            programSchedule.Name,
            programSchedule.KeepMultiPartEpisodesTogether,
            programSchedule.TreatCollectionsAsShows,
            programSchedule.ShuffleScheduleItems,
            programSchedule.RandomStartPoint,
            programSchedule.FixedStartTimeBehavior);

    internal static ProgramScheduleItemViewModel ProjectToViewModel(ProgramScheduleItem programScheduleItem)
    {
        ProgramScheduleItemViewModel vm = programScheduleItem switch
        {
            ProgramScheduleItemDuration duration =>
                new ProgramScheduleItemDurationViewModel(
                    duration.Id,
                    duration.Index,
                    duration.StartType,
                    duration.StartTime,
                    duration.FixedStartTimeBehavior,
                    duration.CollectionType,
                    duration.Collection != null
                        ? MediaCollections.Mapper.ProjectToViewModel(duration.Collection)
                        : null,
                    duration.SmartCollection != null
                        ? MediaCollections.Mapper.ProjectToViewModel(duration.SmartCollection)
                        : null,
                    duration.Playlist != null
                        ? MediaCollections.Mapper.ProjectToViewModel(duration.Playlist)
                        : null,
                    duration.MediaItem switch
                    {
                        Show show => MediaItems.Mapper.ProjectToViewModel(show),
                        Season season => MediaItems.Mapper.ProjectToViewModel(season),
                        Artist artist => MediaItems.Mapper.ProjectToViewModel(artist),
                        _ => null
                    },
                    duration.SearchTitle,
                    duration.SearchQuery,
                    duration.PlaybackOrder,
                    duration.MarathonGroupBy,
                    duration.MarathonShuffleGroups,
                    duration.MarathonShuffleItems,
                    duration.MarathonBatchSize,
                    duration.FillWithGroupMode,
                    duration.PlayoutDuration,
                    duration.TailMode,
                    duration.DiscardToFillAttempts,
                    duration.CustomTitle,
                    duration.GuideMode,
                    duration.ProgramScheduleItemGraphicsElements.Map(ge => Graphics.Mapper.ProjectToViewModel(ge.GraphicsElement))
                        .ToList(),
                    duration.PreferredAudioLanguageCode,
                    duration.PreferredAudioTitle,
                    duration.PreferredSubtitleLanguageCode,
                    duration.SubtitleMode),
            ProgramScheduleItemFlood flood =>
                new ProgramScheduleItemFloodViewModel(
                    flood.Id,
                    flood.Index,
                    flood.StartType,
                    flood.StartTime,
                    flood.FixedStartTimeBehavior,
                    flood.CollectionType,
                    flood.Collection != null
                        ? MediaCollections.Mapper.ProjectToViewModel(flood.Collection)
                        : null,
                    flood.SmartCollection != null
                        ? MediaCollections.Mapper.ProjectToViewModel(flood.SmartCollection)
                        : null,
                    flood.Playlist != null
                        ? MediaCollections.Mapper.ProjectToViewModel(flood.Playlist)
                        : null,
                    flood.MediaItem switch
                    {
                        Show show => MediaItems.Mapper.ProjectToViewModel(show),
                        Season season => MediaItems.Mapper.ProjectToViewModel(season),
                        Artist artist => MediaItems.Mapper.ProjectToViewModel(artist),
                        _ => null
                    },
                    flood.SearchTitle,
                    flood.SearchQuery,
                    flood.PlaybackOrder,
                    flood.MarathonGroupBy,
                    flood.MarathonShuffleGroups,
                    flood.MarathonShuffleItems,
                    flood.MarathonBatchSize,
                    flood.FillWithGroupMode,
                    flood.CustomTitle,
                    flood.GuideMode,
                    flood.ProgramScheduleItemGraphicsElements.Map(ge => Graphics.Mapper.ProjectToViewModel(ge.GraphicsElement))
                        .ToList(),
                    flood.PreferredAudioLanguageCode,
                    flood.PreferredAudioTitle,
                    flood.PreferredSubtitleLanguageCode,
                    flood.SubtitleMode),
            ProgramScheduleItemMultiple multiple =>
                new ProgramScheduleItemMultipleViewModel(
                    multiple.Id,
                    multiple.Index,
                    multiple.StartType,
                    multiple.StartTime,
                    multiple.FixedStartTimeBehavior,
                    multiple.CollectionType,
                    multiple.Collection != null
                        ? MediaCollections.Mapper.ProjectToViewModel(multiple.Collection)
                        : null,
                    multiple.SmartCollection != null
                        ? MediaCollections.Mapper.ProjectToViewModel(multiple.SmartCollection)
                        : null,
                    multiple.Playlist != null
                        ? MediaCollections.Mapper.ProjectToViewModel(multiple.Playlist)
                        : null,
                    multiple.MediaItem switch
                    {
                        Show show => MediaItems.Mapper.ProjectToViewModel(show),
                        Season season => MediaItems.Mapper.ProjectToViewModel(season),
                        Artist artist => MediaItems.Mapper.ProjectToViewModel(artist),
                        _ => null
                    },
                    multiple.SearchTitle,
                    multiple.SearchQuery,
                    multiple.PlaybackOrder,
                    multiple.MarathonGroupBy,
                    multiple.MarathonShuffleGroups,
                    multiple.MarathonShuffleItems,
                    multiple.MarathonBatchSize,
                    multiple.FillWithGroupMode,
                    multiple.MultipleMode,
                    multiple.Count,
                    multiple.CustomTitle,
                    multiple.GuideMode,
                    multiple.ProgramScheduleItemGraphicsElements.Map(ge => Graphics.Mapper.ProjectToViewModel(ge.GraphicsElement))
                        .ToList(),
                    multiple.PreferredAudioLanguageCode,
                    multiple.PreferredAudioTitle,
                    multiple.PreferredSubtitleLanguageCode,
                    multiple.SubtitleMode),
            ProgramScheduleItemOne one =>
                new ProgramScheduleItemOneViewModel(
                    one.Id,
                    one.Index,
                    one.StartType,
                    one.StartTime,
                    one.FixedStartTimeBehavior,
                    one.CollectionType,
                    one.Collection != null
                        ? MediaCollections.Mapper.ProjectToViewModel(one.Collection)
                        : null,
                    one.SmartCollection != null
                        ? MediaCollections.Mapper.ProjectToViewModel(one.SmartCollection)
                        : null,
                    one.Playlist != null
                        ? MediaCollections.Mapper.ProjectToViewModel(one.Playlist)
                        : null,
                    one.MediaItem switch
                    {
                        Show show => MediaItems.Mapper.ProjectToViewModel(show),
                        Season season => MediaItems.Mapper.ProjectToViewModel(season),
                        Artist artist => MediaItems.Mapper.ProjectToViewModel(artist),
                        _ => null
                    },
                    one.SearchTitle,
                    one.SearchQuery,
                    one.PlaybackOrder,
                    one.MarathonGroupBy,
                    one.MarathonShuffleGroups,
                    one.MarathonShuffleItems,
                    one.MarathonBatchSize,
                    one.FillWithGroupMode,
                    one.CustomTitle,
                    one.GuideMode,
                    one.ProgramScheduleItemGraphicsElements.Map(ge => Graphics.Mapper.ProjectToViewModel(ge.GraphicsElement))
                        .ToList(),
                    one.PreferredAudioLanguageCode,
                    one.PreferredAudioTitle,
                    one.PreferredSubtitleLanguageCode,
                    one.SubtitleMode),
            _ => throw new NotSupportedException(
                $"Unsupported program schedule item type {programScheduleItem.GetType().Name}")
        };

        return vm with
        {
            DurationMode = programScheduleItem.DurationMode,
            TargetDuration = programScheduleItem.TargetDuration,
            RespectMediaSkipChapters = programScheduleItem.RespectMediaSkipChapters,
            FillCommercialGapsWithFillers = programScheduleItem.FillCommercialGapsWithFillers
        };
    }
}
