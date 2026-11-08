using System.Linq;
using ErsatzTV.Application.Commercials;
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
        PlayoutMode playoutMode = programScheduleItem.DurationMode == ScheduleItemDurationMode.FixedTimeBlock
            ? PlayoutMode.Duration
            : programScheduleItem.Count switch
            {
                1 => PlayoutMode.One,
                > 1 => PlayoutMode.Multiple,
                _ => PlayoutMode.Flood
            };

        return new ProgramScheduleItemViewModel(
            programScheduleItem.Id,
            programScheduleItem.Index,
            programScheduleItem.StartType,
            programScheduleItem.StartTime,
            programScheduleItem.FixedStartTimeBehavior,
            playoutMode,
            programScheduleItem.CollectionType,
            programScheduleItem.Collection != null
                ? MediaCollections.Mapper.ProjectToViewModel(programScheduleItem.Collection)
                : null,
            programScheduleItem.SmartCollection != null
                ? MediaCollections.Mapper.ProjectToViewModel(programScheduleItem.SmartCollection)
                : null,
            programScheduleItem.Playlist != null
                ? MediaCollections.Mapper.ProjectToViewModel(programScheduleItem.Playlist)
                : null,
            programScheduleItem.MediaItem switch
            {
                Show show => MediaItems.Mapper.ProjectToViewModel(show),
                Season season => MediaItems.Mapper.ProjectToViewModel(season),
                Artist artist => MediaItems.Mapper.ProjectToViewModel(artist),
                _ => null
            },
            programScheduleItem.SearchTitle,
            programScheduleItem.SearchQuery,
            programScheduleItem.PlaybackOrder,
            programScheduleItem.MarathonGroupBy,
            programScheduleItem.MarathonShuffleGroups,
            programScheduleItem.MarathonShuffleItems,
            programScheduleItem.FillWithGroupMode,
            programScheduleItem.CustomTitle,
            programScheduleItem.GuideMode,
            programScheduleItem.PreferredAudioLanguageCode,
            programScheduleItem.PreferredAudioTitle,
            programScheduleItem.PreferredSubtitleLanguageCode,
            programScheduleItem.SubtitleMode,
            programScheduleItem.Count,
            programScheduleItem.IsRerun,
            programScheduleItem.RerunWindowDays)
        {
            DurationMode = programScheduleItem.DurationMode,
            TargetDuration = programScheduleItem.TargetDuration,
            RespectMediaSkipChapters = programScheduleItem.RespectMediaSkipChapters,
            FillCommercialGapsWithFillers = programScheduleItem.FillCommercialGapsWithFillers,
            ScreenLayoutId = programScheduleItem.ScreenLayoutId,
            ScreenLayoutName = programScheduleItem.ScreenLayout?.Name,
            Commercials = programScheduleItem.Commercials?.Select(c => new ItemCommercialViewModel(
                c.Id,
                c.CommercialPresetId,
                c.CommercialPreset?.Name,
                c.Placement)).ToList() ?? []
        };
    }
}
