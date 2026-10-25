using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Extensions;
using ErsatzTV.Core.Interfaces.Scheduling;
using Humanizer;
using Microsoft.Extensions.Logging;

namespace ErsatzTV.Core.Scheduling;

[SuppressMessage("Design", "CA1000:Do not declare static members on generic types")]
public abstract class PlayoutModeSchedulerBase<T>(ILogger logger) : IPlayoutModeScheduler<T>
    where T : ProgramScheduleItem
{
    private static readonly TimeSpan MaximumFlexibleWait = TimeSpan.FromHours(12);

    private static readonly JsonSerializerOptions Options = new()
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false
    };

    protected ILogger Logger { get; } = logger;

    public abstract PlayoutSchedulerResult Schedule(
        PlayoutBuilderState playoutBuilderState,
        Dictionary<CollectionKey, IMediaCollectionEnumerator> collectionEnumerators,
        T scheduleItem,
        ProgramScheduleItem nextScheduleItem,
        DateTimeOffset hardStop,
        Random random,
        CancellationToken cancellationToken);

    public static DateTimeOffset GetStartTimeAfter(
        PlayoutBuilderState state,
        ProgramScheduleItem scheduleItem,
        Option<ILogger> maybeLogger,
        bool isPeek = false)
    {
        DateTimeOffset startTime = state.CurrentTime.ToLocalTime();

        bool isIncomplete = !isPeek &&
                            (state.MultipleRemaining.IsSome ||
                             state.DurationFinish.IsSome ||
                             state.InFlood ||
                             state.InDurationFiller);

        if (scheduleItem.StartType == StartType.Fixed && !isIncomplete)
        {
            TimeSpan itemStartTime = scheduleItem.StartTime.GetValueOrDefault();

            DateTime date = startTime.Date;
            var withStartTime = new DateTime(
                date.Year,
                date.Month,
                date.Day,
                0,
                0,
                0,
                DateTimeKind.Unspecified).Add(itemStartTime);

            DateTimeOffset result = new DateTimeOffset(withStartTime, TimeZoneInfo.Local.GetUtcOffset(withStartTime));

            DateTime tomorrowWithStartTime = withStartTime.AddDays(1);
            DateTimeOffset tomorrowResult = new DateTimeOffset(
                tomorrowWithStartTime,
                TimeZoneInfo.Local.GetUtcOffset(tomorrowWithStartTime));

            FixedStartTimeBehavior? fixedStartTimeBehavior = scheduleItem.FixedStartTimeBehavior;
            if (fixedStartTimeBehavior is null && scheduleItem.ProgramSchedule is not null)
            {
                fixedStartTimeBehavior = scheduleItem.ProgramSchedule.FixedStartTimeBehavior;
            }

            switch (fixedStartTimeBehavior)
            {
                case FixedStartTimeBehavior.WaitUntilNext:
                    if (isPeek && state.InFlood && startTime > result)
                    {
                        startTime = tomorrowResult;
                    }
                    else if (startTime <= result)
                    {
                        startTime = result;
                    }
                    // else startTime > result: previous item overflowed, WaitUntilNext waits for it to finish (startTime remains state.CurrentTime)
                    break;

                case FixedStartTimeBehavior.CutOffCurrent:
                    if (isPeek && state.InFlood && startTime > result)
                    {
                        startTime = tomorrowResult;
                    }
                    else
                    {
                        startTime = result;
                    }
                    break;

                case FixedStartTimeBehavior.Flexible:
                    if (isPeek && state.InFlood && startTime > result)
                    {
                        startTime = tomorrowResult;
                    }
                    else
                    {
                        DateTimeOffset nextOccurrence = result >= startTime ? result : tomorrowResult;
                        if (nextOccurrence - startTime <= MaximumFlexibleWait)
                        {
                            startTime = nextOccurrence;
                        }
                    }

                    break;

                case FixedStartTimeBehavior.Strict:
                default:
                    startTime = startTime.TimeOfDay > itemStartTime ? result.AddDays(1) : result;
                    break;
            }

            TimeSpan gap = startTime - state.CurrentTime;
            if (gap > TimeSpan.FromHours(1) && (fixedStartTimeBehavior == FixedStartTimeBehavior.Strict || fixedStartTimeBehavior == FixedStartTimeBehavior.CutOffCurrent) &&
                result.TimeOfDay < state.CurrentTime.ToLocalTime().TimeOfDay)
            {
                foreach (ILogger logger in maybeLogger)
                {
                    logger.LogWarning(
                        "Offline playout gap of {Gap} caused by strict fixed start time {StartTime} before current time {CurrentTime} on schedule {Name}",
                        gap.Humanize(),
                        result.TimeOfDay,
                        state.CurrentTime.TimeOfDay,
                        scheduleItem.ProgramSchedule?.Name ?? "unknown");
                }
            }
        }

        return startTime;
    }

    protected void LogScheduledItem(
        ProgramScheduleItem scheduleItem,
        MediaItem mediaItem,
        DateTimeOffset startTime) =>
        Logger.LogDebug(
            "Scheduling media item: {ScheduleItemNumber} / {CollectionType} / {MediaItemId} - {MediaItemTitle} / {StartTime}",
            scheduleItem.Index,
            scheduleItem.CollectionType,
            mediaItem.Id,
            PlayoutBuilder.DisplayTitle(mediaItem),
            startTime);

    protected abstract string SchedulingContextName { get; }

    protected string GetSchedulingContext(
        ProgramScheduleItem scheduleItem,
        IMediaCollectionEnumerator enumerator)
    {
        var context = new ClassicSchedulingContext(
            SchedulingContextName,
            scheduleItem.ProgramScheduleId,
            scheduleItem.Id,
            enumerator.SchedulingContextName,
            enumerator.State.Seed,
            enumerator.State.Index);

        return JsonSerializer.Serialize(context, Options);
    }
}
