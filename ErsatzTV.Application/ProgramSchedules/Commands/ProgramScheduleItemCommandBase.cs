using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Infrastructure.Data;
using ErsatzTV.Infrastructure.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ErsatzTV.Application.ProgramSchedules;

public abstract class ProgramScheduleItemCommandBase
{
    protected static Task<Validation<BaseError, ProgramSchedule>> ProgramScheduleMustExist(
        TvContext dbContext,
        int programScheduleId,
        CancellationToken cancellationToken) =>
        dbContext.ProgramSchedules
            .Include(ps => ps.Items)
                .ThenInclude(i => i.Commercials)
            .Include(ps => ps.Playouts)
            .SelectOneAsync(ps => ps.Id, ps => ps.Id == programScheduleId, cancellationToken)
            .Map(o => o.ToValidation<BaseError>("[ProgramScheduleId] does not exist."));

    protected static Validation<BaseError, ProgramSchedule> PlayoutModeMustBeValid(
        IProgramScheduleItemRequest item,
        ProgramSchedule programSchedule) =>
        programSchedule;

    protected static Validation<BaseError, ProgramSchedule> CollectionTypeMustBeValid(
        IProgramScheduleItemRequest item,
        ProgramSchedule programSchedule)
    {
        switch (item.CollectionType)
        {
            case CollectionType.Collection:
                if (item.CollectionId is null)
                {
                    return BaseError.New("[Collection] is required for collection type 'Collection'");
                }

                break;
            case CollectionType.TelevisionShow:
                if (item.MediaItemId is null)
                {
                    return BaseError.New("[MediaItem] is required for collection type 'TelevisionShow'");
                }

                break;
            case CollectionType.TelevisionSeason:
                if (item.MediaItemId is null)
                {
                    return BaseError.New("[MediaItem] is required for collection type 'TelevisionSeason'");
                }

                break;
            case CollectionType.Artist:
                if (item.MediaItemId is null)
                {
                    return BaseError.New("[MediaItem] is required for collection type 'Artist'");
                }

                break;
            case CollectionType.SmartCollection:
                if (item.SmartCollectionId is null)
                {
                    return BaseError.New("[SmartCollection] is required for collection type 'SmartCollection'");
                }

                break;
            case CollectionType.Playlist:
                if (item.PlaylistId is null)
                {
                    return BaseError.New("[Playlist] is required for collection type 'Playlist'");
                }

                break;
            case CollectionType.SearchQuery:
                if (string.IsNullOrWhiteSpace(item.SearchQuery))
                {
                    return BaseError.New("[SearchQuery] is required for collection type 'SearchQuery'");
                }

                break;
            default:
                return BaseError.New("[CollectionType] is invalid");
        }

        return programSchedule;
    }

    protected static ProgramScheduleItem BuildItem(
        ProgramSchedule programSchedule,
        int index,
        IProgramScheduleItemRequest item)
    {
        int? count = item.Count;
        if (!count.HasValue && int.TryParse(item.MultipleCount, out int parsedCount))
        {
            count = parsedCount;
        }

        return new ProgramScheduleItem
        {
            ProgramScheduleId = programSchedule.Id,
            Index = index,
            StartType = item.StartType,
            StartTime = FixStartTime(item.StartTime),
            FixedStartTimeBehavior = item.FixedStartTimeBehavior,
            Count = count,
            DurationMode = item.DurationMode,
            TargetDuration = item.TargetDuration,
            IsRerun = item.IsRerun,
            RerunWindowDays = item.RerunWindowDays,
            CollectionType = item.CollectionType,
            CollectionId = item.CollectionId,
            SmartCollectionId = item.SmartCollectionId,
            MediaItemId = item.MediaItemId,
            PlaylistId = item.PlaylistId,
            SearchTitle = item.SearchTitle,
            SearchQuery = item.SearchQuery,
            PlaybackOrder = item.PlaybackOrder,
            MarathonGroupBy = item.MarathonGroupBy,
            MarathonShuffleGroups = item.MarathonShuffleGroups,
            MarathonShuffleItems = item.MarathonShuffleItems,
            FillWithGroupMode = item.FillWithGroupMode,
            CustomTitle = item.CustomTitle,
            GuideMode = item.GuideMode,
            PreferredAudioLanguageCode = item.PreferredAudioLanguageCode,
            PreferredAudioTitle = item.PreferredAudioTitle,
            PreferredSubtitleLanguageCode = item.PreferredSubtitleLanguageCode,
            SubtitleMode = item.SubtitleMode,
            RespectMediaSkipChapters = item.RespectMediaSkipChapters,
            FillCommercialGapsWithFillers = item.FillCommercialGapsWithFillers,
            ScreenLayoutId = item.ScreenLayoutId,
            Commercials = item.Commercials?.Select(c => new ProgramScheduleItemCommercial
            {
                CommercialPresetId = c.CommercialPresetId,
                Placement = c.Placement
            }).ToList() ?? new List<ProgramScheduleItemCommercial>()
        };
    }

    private static TimeSpan? FixStartTime(TimeSpan? startTime) =>
        startTime.HasValue && startTime.Value >= TimeSpan.FromDays(1)
            ? startTime.Value.Subtract(TimeSpan.FromDays(1))
            : startTime;
}
