using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Filler;
using ErsatzTV.Core.Domain.Scheduling;
using ErsatzTV.Core.Extensions;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Scheduling;
using LanguageExt.UnsafeValueAccess;
using Microsoft.Extensions.Logging;

namespace ErsatzTV.Core.Scheduling;

public class ProgramScheduleItemScheduler(ILogger logger, IMediaCollectionRepository mediaCollectionRepository = null)
    : PlayoutModeSchedulerBase<ProgramScheduleItem>(logger)
{
    public static List<MediaItem> FilterForRerun(
        List<MediaItem> candidateItems,
        IEnumerable<PlayoutHistory> history,
        DateTimeOffset now,
        int? windowDays,
        ILogger schedulerLogger = null) =>
        RerunMediaFilter.FilterForRerun(candidateItems, history, now, windowDays, schedulerLogger);

    protected override string SchedulingContextName => "ProgramScheduleItem";

    public override PlayoutSchedulerResult Schedule(
        PlayoutBuilderState playoutBuilderState,
        Dictionary<CollectionKey, IMediaCollectionEnumerator> collectionEnumerators,
        ProgramScheduleItem scheduleItem,
        ProgramScheduleItem nextScheduleItem,
        DateTimeOffset hardStop,
        Random random,
        CancellationToken cancellationToken)
    {
        // 1. FixedTimeBlock (duration mode)
        if (scheduleItem.DurationMode == ScheduleItemDurationMode.FixedTimeBlock && scheduleItem.TargetDuration.HasValue)
        {
            return ScheduleFixedTimeBlock(
                playoutBuilderState,
                collectionEnumerators,
                scheduleItem,
                nextScheduleItem,
                hardStop,
                random,
                cancellationToken);
        }

        // 2. Count mode (Count = 1 or Count = N)
        if (scheduleItem.Count.HasValue && scheduleItem.Count.Value > 0)
        {
            return ScheduleCount(
                playoutBuilderState,
                collectionEnumerators,
                scheduleItem,
                nextScheduleItem,
                hardStop,
                random,
                cancellationToken);
        }

        // 3. Flood mode (Count is null: all items until next fixed item or hard stop)
        return ScheduleFlood(
            playoutBuilderState,
            collectionEnumerators,
            scheduleItem,
            nextScheduleItem,
            hardStop,
            random,
            cancellationToken);
    }

    private static TimeSpan GetItemDuration(ProgramScheduleItem scheduleItem, MediaItem mediaItem)
    {
        if (scheduleItem.RespectMediaSkipChapters)
        {
            return mediaItem.GetEffectiveDuration(out _);
        }

        return mediaItem.GetDurationForPlayout();
    }

    private PlayoutSchedulerResult ScheduleFixedTimeBlock(
        PlayoutBuilderState playoutBuilderState,
        Dictionary<CollectionKey, IMediaCollectionEnumerator> collectionEnumerators,
        ProgramScheduleItem scheduleItem,
        ProgramScheduleItem nextScheduleItem,
        DateTimeOffset hardStop,
        Random random,
        CancellationToken cancellationToken)
    {
        var warnings = new PlayoutBuildWarnings();
        var playoutItems = new List<PlayoutItem>();

        PlayoutBuilderState nextState = playoutBuilderState;
        var willFinishInTime = true;

        IMediaCollectionEnumerator contentEnumerator =
            collectionEnumerators[CollectionKey.ForScheduleItem(scheduleItem)];

        TimeSpan playoutDuration = scheduleItem.TargetDuration.Value;

        Option<DateTimeOffset> durationUntil = None;

        while (contentEnumerator.Current.IsSome && willFinishInTime &&
               nextState.CurrentTime < nextState.DurationFinish.IfNone(SystemTime.MaxValueUtc))
        {
            MediaItem mediaItem = contentEnumerator.Current.ValueUnsafe();

            // find when we should start this item, based on the current time
            DateTimeOffset itemStartTime = GetStartTimeAfter(nextState, scheduleItem, Option<ILogger>.Some(Logger));
            if (itemStartTime >= nextState.DurationFinish.IfNone(SystemTime.MaxValueUtc) ||
                (playoutItems.Count == 0 && itemStartTime >= hardStop))
            {
                nextState = nextState with { CurrentTime = hardStop };
                break;
            }

            TimeSpan itemDuration = GetItemDuration(scheduleItem, mediaItem);

            if (nextState.DurationFinish.IsNone)
            {
                nextState = nextState with
                {
                    DurationFinish = itemStartTime + playoutDuration
                };

                durationUntil = nextState.DurationFinish;
            }

            if (itemDuration > playoutDuration)
            {
                var fail = false;
                foreach (TimeSpan minimumDuration in contentEnumerator.MinimumDuration)
                {
                    if (minimumDuration > playoutDuration)
                    {
                        Logger.LogError(
                            "Collection with minimum duration {Duration:hh\\:mm\\:ss} will never fit in schedule item with duration {PlayoutDuration:hh\\:mm\\:ss}; skipping this schedule item!",
                            minimumDuration,
                            playoutDuration);

                        nextState = nextState with
                        {
                            DurationFinish = None
                        };

                        nextState.ScheduleItemsEnumerator.MoveNext();
                        fail = true;
                    }
                }

                if (fail)
                {
                    break;
                }

                Logger.LogWarning(
                    "Skipping playout item {Title} with duration {Duration:hh\\:mm\\:ss} that will never fit in schedule item duration {PlayoutDuration:hh\\:mm\\:ss}",
                    PlayoutBuilder.DisplayTitle(mediaItem),
                    itemDuration,
                    playoutDuration);

                contentEnumerator.MoveNext(Option<DateTimeOffset>.None);
                continue;
            }

            var builtItems = CommercialPlayoutBuilder.BuildItemWithCommercials(
                scheduleItem.Commercials,
                mediaItem,
                itemStartTime,
                itemDuration,
                playoutBuilderState.PlayoutId,
                nextState.NextGuideGroup,
                scheduleItem.CustomTitle,
                GetSchedulingContext(scheduleItem, contentEnumerator),
                mediaCollectionRepository,
                random);

            durationUntil.Do(du => builtItems.ForEach(bi => bi.GuideFinish = du.UtcDateTime));

            DateTimeOffset durationFinish = nextState.DurationFinish.IfNone(SystemTime.MaxValueUtc);

            var enumeratorStates = new Dictionary<CollectionKey, CollectionEnumeratorState>();
            foreach ((CollectionKey key, IMediaCollectionEnumerator enumerator) in collectionEnumerators)
            {
                enumeratorStates.Add(key, enumerator.State.Clone());
            }

            DateTimeOffset itemEndTime = builtItems.Last().FinishOffset;

            willFinishInTime = itemStartTime > durationFinish ||
                               itemEndTime <= durationFinish;
            if (willFinishInTime)
            {
                playoutItems.AddRange(builtItems);

                nextState = nextState with
                {
                    CurrentTime = itemEndTime,
                    NextGuideGroup = string.IsNullOrWhiteSpace(scheduleItem.CustomTitle)
                        ? nextState.IncrementGuideGroup
                        : nextState.NextGuideGroup
                };

                contentEnumerator.MoveNext(itemStartTime);
            }
            else
            {
                // reset enumerators
                foreach ((CollectionKey key, IMediaCollectionEnumerator enumerator) in collectionEnumerators)
                {
                    enumerator.ResetState(enumeratorStates[key]);
                }

                TimeSpan durationBlock = itemEndTime - itemStartTime;
                if (durationBlock > playoutDuration)
                {
                    Logger.LogWarning(
                        "Unable to schedule duration block of {DurationBlock:hh\\:mm\\:ss} which is longer than the configured playout duration {PlayoutDuration:hh\\:mm\\:ss}",
                        durationBlock,
                        playoutDuration);
                }

                nextState = nextState with
                {
                    DurationFinish = None
                };

                nextState.ScheduleItemsEnumerator.MoveNext();
            }
        }

        if (nextState.DurationFinish.IsSome && nextState.CurrentTime >= nextState.DurationFinish.ValueUnsafe())
        {
            nextState = nextState with
            {
                DurationFinish = None
            };

            nextState.ScheduleItemsEnumerator.MoveNext();
        }

        // Calculate net content duration and remaining gap (folga)
        TimeSpan totalScheduled = TimeSpan.FromTicks(playoutItems
            .Sum(p => (p.Finish - p.Start).Ticks));

        TimeSpan folga = playoutDuration > totalScheduled ? playoutDuration - totalScheduled : TimeSpan.Zero;

        // T2.8: Preencher a folga restante com Filler se configurado
        var fillerCommercials = scheduleItem.Commercials?
            .Where(c => CommercialPlayoutBuilder.GetEffectivePlacement(c.Placement, c.CommercialPreset?.Kind) == CommercialBreakPlacement.GapFiller)
            .ToList() ?? [];

        if (fillerCommercials.Count > 0 && folga > TimeSpan.Zero)
        {
            DateTimeOffset fillerStart = nextState.CurrentTime;

            foreach (ProgramScheduleItemCommercial comm in fillerCommercials)
            {
                if (folga <= TimeSpan.Zero) break;

                List<MediaItem> fillerItems = CommercialPlayoutBuilder.ResolveCommercialMediaItemsSync(
                    comm.CommercialPreset,
                    mediaCollectionRepository,
                    random);

                if (fillerItems.Count == 0) continue;

                int fillerIdx = 0;
                while (folga > TimeSpan.Zero && fillerIdx < 100)
                {
                    MediaItem fItem = fillerItems[fillerIdx % fillerItems.Count];
                    TimeSpan fDur = CommercialPlayoutBuilder.GetMediaDuration(fItem);
                    if (fDur <= TimeSpan.Zero) fDur = TimeSpan.FromMinutes(1);

                    if (comm.CommercialPreset?.StrictDuration == true && fDur > folga)
                    {
                        break;
                    }

                    TimeSpan toFill = fDur > folga ? folga : fDur;

                    var fillerPlayoutItem = new PlayoutItem
                    {
                        PlayoutId = playoutBuilderState.PlayoutId,
                        MediaItemId = fItem.Id,
                        Start = fillerStart.UtcDateTime,
                        Finish = (fillerStart + toFill).UtcDateTime,
                        InPoint = TimeSpan.Zero,
                        OutPoint = toFill,
                        GuideGroup = nextState.NextGuideGroup,
                        FillerKind = FillerKind.Tail,
                        CustomTitle = scheduleItem.CustomTitle,
                        SchedulingContext = GetSchedulingContext(scheduleItem, contentEnumerator)
                    };

                    durationUntil.Do(du => fillerPlayoutItem.GuideFinish = du.UtcDateTime);

                    playoutItems.Add(fillerPlayoutItem);
                    fillerStart += toFill;
                    folga -= toFill;
                    fillerIdx++;
                }
            }

            if (folga < TimeSpan.Zero) folga = TimeSpan.Zero;
            nextState = nextState with { CurrentTime = fillerStart };
        }

        if (playoutItems.Select(pi => pi.GuideGroup).Distinct().Count() != 1)
        {
            nextState = nextState with { NextGuideGroup = nextState.DecrementGuideGroup };
        }

        var playoutItemsToClear = playoutItems
            .Filter(pi => pi.FillerKind == FillerKind.None)
            .ToList();

        PlayoutItem lastItem = playoutItems.MaxBy(pi => pi.FinishOffset);
        if (nextState.DurationFinish.IsNone)
        {
            playoutItemsToClear.Remove(lastItem);
        }

        if (lastItem != null && durationUntil.IsSome)
        {
            lastItem.GuideFinish = durationUntil.ValueUnsafe().UtcDateTime;
        }

        foreach (PlayoutItem item in playoutItemsToClear)
        {
            if (item != lastItem)
            {
                item.GuideFinish = null;
            }
        }

        nextState = nextState with { NextGuideGroup = nextState.IncrementGuideGroup };

        return new PlayoutSchedulerResult(nextState, playoutItems, warnings, folga);
    }

    private PlayoutSchedulerResult ScheduleCount(
        PlayoutBuilderState playoutBuilderState,
        Dictionary<CollectionKey, IMediaCollectionEnumerator> collectionEnumerators,
        ProgramScheduleItem scheduleItem,
        ProgramScheduleItem nextScheduleItem,
        DateTimeOffset hardStop,
        Random random,
        CancellationToken cancellationToken)
    {
        var warnings = new PlayoutBuildWarnings();
        var playoutItems = new List<PlayoutItem>();

        DateTimeOffset firstStart = GetStartTimeAfter(playoutBuilderState, scheduleItem, Option<ILogger>.Some(Logger));
        if (firstStart >= hardStop)
        {
            playoutBuilderState = playoutBuilderState with { CurrentTime = hardStop };
            return new PlayoutSchedulerResult(playoutBuilderState, playoutItems, warnings);
        }

        IMediaCollectionEnumerator contentEnumerator =
            collectionEnumerators[CollectionKey.ForScheduleItem(scheduleItem)];

        PlayoutBuilderState nextState = playoutBuilderState with
        {
            CurrentTime = firstStart,
            MultipleRemaining = playoutBuilderState.MultipleRemaining.IfNone(scheduleItem.Count.GetValueOrDefault(1))
        };

        // Determine if next schedule item is Fixed and demands CutOffCurrent
        Option<DateTimeOffset> nextFixedCutOffStart = None;
        if (nextScheduleItem != null &&
            nextScheduleItem.Id != scheduleItem.Id &&
            nextScheduleItem.StartType == StartType.Fixed &&
            nextScheduleItem.StartTime.HasValue)
        {
            FixedStartTimeBehavior behavior = nextScheduleItem.FixedStartTimeBehavior ??
                nextScheduleItem.ProgramSchedule?.FixedStartTimeBehavior ??
                FixedStartTimeBehavior.WaitUntilNext;

            if (behavior == FixedStartTimeBehavior.CutOffCurrent)
            {
                DateTimeOffset nextStart = GetStartTimeAfter(
                    nextState,
                    nextScheduleItem,
                    Option<ILogger>.None,
                    isPeek: true);

                nextFixedCutOffStart = Some(nextStart);
            }
        }

        while (contentEnumerator.Current.IsSome && nextState.MultipleRemaining > 0 &&
               nextState.CurrentTime < hardStop)
        {
            MediaItem mediaItem = contentEnumerator.Current.ValueUnsafe();

            DateTimeOffset itemStartTime = GetStartTimeAfter(nextState, scheduleItem, Option<ILogger>.Some(Logger));
            TimeSpan itemDuration = GetItemDuration(scheduleItem, mediaItem);

            DateTimeOffset itemEndTime = itemStartTime + itemDuration;

            bool isCutOff = false;
            foreach (DateTimeOffset cutOffTime in nextFixedCutOffStart)
            {
                if (itemStartTime < cutOffTime && itemEndTime > cutOffTime)
                {
                    itemDuration = cutOffTime - itemStartTime;
                    itemEndTime = cutOffTime;
                    isCutOff = true;
                }
                else if (itemStartTime >= cutOffTime)
                {
                    isCutOff = true;
                    break;
                }
            }

            if (isCutOff && itemDuration <= TimeSpan.Zero)
            {
                break;
            }

            var builtItems = CommercialPlayoutBuilder.BuildItemWithCommercials(
                scheduleItem.Commercials,
                mediaItem,
                itemStartTime,
                itemDuration,
                playoutBuilderState.PlayoutId,
                nextState.NextGuideGroup,
                scheduleItem.CustomTitle,
                GetSchedulingContext(scheduleItem, contentEnumerator),
                mediaCollectionRepository,
                random);

            playoutItems.AddRange(builtItems);
            DateTimeOffset blockEnd = builtItems.Last().FinishOffset;

            nextState = nextState with
            {
                CurrentTime = blockEnd,
                MultipleRemaining = nextState.MultipleRemaining.Map(i => i - 1),
                NextGuideGroup = string.IsNullOrWhiteSpace(scheduleItem.CustomTitle)
                    ? nextState.IncrementGuideGroup
                    : nextState.NextGuideGroup
            };

            contentEnumerator.MoveNext(builtItems[0].StartOffset);

            if (isCutOff)
            {
                nextState = nextState with { MultipleRemaining = None };
                break;
            }
        }

        if (nextState.MultipleRemaining.IfNone(-1) == 0 || nextState.MultipleRemaining.IsNone)
        {
            nextState = nextState with
            {
                MultipleRemaining = None,
                NextGuideGroup = playoutItems.Select(pi => pi.GuideGroup).Distinct().Count() != 1
                    ? nextState.DecrementGuideGroup
                    : nextState.NextGuideGroup
            };

            nextState.ScheduleItemsEnumerator.MoveNext();
        }

        nextState = nextState with { NextGuideGroup = nextState.IncrementGuideGroup };

        return new PlayoutSchedulerResult(nextState, playoutItems, warnings);
    }

    private PlayoutSchedulerResult ScheduleFlood(
        PlayoutBuilderState playoutBuilderState,
        Dictionary<CollectionKey, IMediaCollectionEnumerator> collectionEnumerators,
        ProgramScheduleItem scheduleItem,
        ProgramScheduleItem nextScheduleItem,
        DateTimeOffset hardStop,
        Random random,
        CancellationToken cancellationToken)
    {
        var warnings = new PlayoutBuildWarnings();
        var playoutItems = new List<PlayoutItem>();

        PlayoutBuilderState nextState = playoutBuilderState;
        var willFinishInTime = true;

        IMediaCollectionEnumerator contentEnumerator =
            collectionEnumerators[CollectionKey.ForScheduleItem(scheduleItem)];

        ProgramScheduleItem peekScheduleItem = nextScheduleItem;
        var scheduledNone = false;

        while (contentEnumerator.Current.IsSome && nextState.CurrentTime < hardStop && willFinishInTime)
        {
            MediaItem mediaItem = contentEnumerator.Current.ValueUnsafe();

            DateTimeOffset itemStartTime = GetStartTimeAfter(nextState, scheduleItem, Option<ILogger>.Some(Logger));
            if (itemStartTime >= hardStop)
            {
                scheduledNone = playoutItems.Count == 0;
                nextState = nextState with { CurrentTime = hardStop };
                break;
            }

            TimeSpan itemDuration = GetItemDuration(scheduleItem, mediaItem);

            DateTimeOffset peekScheduleItemStart =
                peekScheduleItem != null && scheduleItem.Id != peekScheduleItem.Id && peekScheduleItem.StartType == StartType.Fixed
                    ? GetStartTimeAfter(nextState with { InFlood = true }, peekScheduleItem, Option<ILogger>.None, true)
                    : DateTimeOffset.MaxValue;

            if (itemDuration == TimeSpan.Zero && mediaItem is RemoteStream)
            {
                itemDuration = itemStartTime != peekScheduleItemStart && peekScheduleItemStart < hardStop
                    ? peekScheduleItemStart - itemStartTime
                    : hardStop - itemStartTime;
            }

            DateTimeOffset itemEndTime = itemStartTime + itemDuration;

            FixedStartTimeBehavior peekBehavior = peekScheduleItem?.FixedStartTimeBehavior ??
                peekScheduleItem?.ProgramSchedule?.FixedStartTimeBehavior ??
                FixedStartTimeBehavior.WaitUntilNext;

            bool isCutOff = false;
            if (peekScheduleItem != null &&
                peekScheduleItem.StartType == StartType.Fixed &&
                scheduleItem.Id != peekScheduleItem.Id &&
                itemStartTime < peekScheduleItemStart &&
                itemEndTime > peekScheduleItemStart &&
                peekBehavior == FixedStartTimeBehavior.CutOffCurrent)
            {
                itemDuration = peekScheduleItemStart - itemStartTime;
                itemEndTime = peekScheduleItemStart;
                isCutOff = true;
                willFinishInTime = true;
            }
            else
            {
                willFinishInTime = peekScheduleItemStart < itemStartTime ||
                                   peekScheduleItemStart >= itemEndTime;
            }

            var enumeratorStates = new Dictionary<CollectionKey, CollectionEnumeratorState>();
            foreach ((CollectionKey key, IMediaCollectionEnumerator enumerator) in collectionEnumerators)
            {
                enumeratorStates.Add(key, enumerator.State.Clone());
            }

            if (willFinishInTime)
            {
                var builtItems = CommercialPlayoutBuilder.BuildItemWithCommercials(
                    scheduleItem.Commercials,
                    mediaItem,
                    itemStartTime,
                    itemDuration,
                    playoutBuilderState.PlayoutId,
                    nextState.NextGuideGroup,
                    scheduleItem.CustomTitle,
                    GetSchedulingContext(scheduleItem, contentEnumerator),
                    mediaCollectionRepository,
                    random);

                playoutItems.AddRange(builtItems);
                DateTimeOffset blockEnd = builtItems.Last().FinishOffset;

                nextState = nextState with
                {
                    CurrentTime = blockEnd,
                    InFlood = true,
                    NextGuideGroup = string.IsNullOrWhiteSpace(scheduleItem.CustomTitle)
                        ? nextState.IncrementGuideGroup
                        : nextState.NextGuideGroup
                };

                contentEnumerator.MoveNext(itemStartTime);

                if (isCutOff)
                {
                    break;
                }
            }
            else
            {
                foreach ((CollectionKey key, IMediaCollectionEnumerator enumerator) in collectionEnumerators)
                {
                    enumerator.ResetState(enumeratorStates[key]);
                }
            }
        }

        nextState = nextState with
        {
            InFlood = playoutItems.Count != 0 && nextState.CurrentTime >= hardStop,
            NextGuideGroup = playoutItems.Select(pi => pi.GuideGroup).Distinct().Count() != 1
                ? nextState.DecrementGuideGroup
                : nextState.NextGuideGroup
        };

        if (!nextState.InFlood && !scheduledNone)
        {
            nextState.ScheduleItemsEnumerator.MoveNext();
        }

        nextState = nextState with { NextGuideGroup = nextState.IncrementGuideGroup };

        return new PlayoutSchedulerResult(nextState, playoutItems, warnings);
    }
}
