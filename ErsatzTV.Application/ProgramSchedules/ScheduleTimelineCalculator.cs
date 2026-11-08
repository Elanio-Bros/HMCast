using System;
using System.Collections.Generic;
using System.Linq;
using ErsatzTV.Core.Domain;

namespace ErsatzTV.Application.ProgramSchedules;

public record ScheduleTimelineItemInput(
    int Index,
    string Title,
    StartType StartType,
    TimeSpan? StartTime,
    TimeSpan Duration,
    string CustomColor = null);

public record ScheduleTimelineSegment(
    bool IsGap,
    int? ItemIndex,
    string Title,
    TimeSpan StartTime,
    TimeSpan EndTime,
    TimeSpan Duration,
    double StartPercent,
    double WidthPercent,
    string Color = null)
{
    public int DurationMinutes => (int)Math.Round(Duration.TotalMinutes);
}

public record ScheduleTimelineResult(
    TimeSpan TotalScheduledDuration,
    TimeSpan TotalGapDuration,
    TimeSpan OverflowDuration,
    bool HasOverflow,
    int OverflowMinutes,
    bool IsExact24Hours,
    IReadOnlyList<ScheduleTimelineSegment> Segments,
    IReadOnlyList<ScheduleTimelineSegment> ScheduledBlocks,
    IReadOnlyList<ScheduleTimelineSegment> Gaps);

public static class ScheduleTimelineCalculator
{
    public static readonly TimeSpan DayDuration = TimeSpan.FromHours(24);
    public const double DaySeconds = 86400.0;

    private static readonly string[] DefaultPalette =
    [
        "#1976D2", // Blue 700
        "#388E3C", // Green 700
        "#F57C00", // Orange 700
        "#7B1FA2", // Purple 700
        "#0097A7", // Cyan 700
        "#C2185B", // Pink 700
        "#5D4037", // Brown 700
        "#455A64", // Blue Grey 700
        "#E64A19", // Deep Orange 700
        "#512DA8", // Deep Purple 700
        "#00796B", // Teal 700
        "#689F38"  // Light Green 800
    ];

    public static ScheduleTimelineResult Calculate(params ScheduleTimelineItemInput[] items) =>
        Calculate((IEnumerable<ScheduleTimelineItemInput>)items);

    public static ScheduleTimelineResult Calculate(IEnumerable<ScheduleTimelineItemInput> items)
    {
        var inputList = items?.OrderBy(i => i.Index).ToList() ?? [];
        var segments = new List<ScheduleTimelineSegment>();
        var scheduledBlocks = new List<ScheduleTimelineSegment>();
        var gaps = new List<ScheduleTimelineSegment>();

        if (inputList.Count == 0)
        {
            var emptyGap = new ScheduleTimelineSegment(
                IsGap: true,
                ItemIndex: null,
                Title: string.Empty,
                StartTime: TimeSpan.Zero,
                EndTime: DayDuration,
                Duration: DayDuration,
                StartPercent: 0.0,
                WidthPercent: 100.0,
                Color: null);

            segments.Add(emptyGap);
            gaps.Add(emptyGap);

            return new ScheduleTimelineResult(
                TotalScheduledDuration: TimeSpan.Zero,
                TotalGapDuration: DayDuration,
                OverflowDuration: TimeSpan.Zero,
                HasOverflow: false,
                OverflowMinutes: 0,
                IsExact24Hours: false,
                Segments: segments,
                ScheduledBlocks: scheduledBlocks,
                Gaps: gaps);
        }

        var currentTime = TimeSpan.Zero;
        var totalScheduledDuration = TimeSpan.Zero;
        var totalGapDuration = TimeSpan.Zero;

        for (int i = 0; i < inputList.Count; i++)
        {
            var item = inputList[i];
            var duration = item.Duration > TimeSpan.Zero ? item.Duration : TimeSpan.Zero;

            TimeSpan itemStart;
            if (item.StartType == StartType.Fixed && item.StartTime.HasValue)
            {
                var fixedStart = item.StartTime.Value;
                if (fixedStart > currentTime)
                {
                    // Folga detectada antes do item
                    var gapDuration = fixedStart - currentTime;
                    var gapStartPercent = (currentTime.TotalSeconds / DaySeconds) * 100.0;
                    var gapWidthPercent = (gapDuration.TotalSeconds / DaySeconds) * 100.0;

                    var gap = new ScheduleTimelineSegment(
                        IsGap: true,
                        ItemIndex: null,
                        Title: string.Empty,
                        StartTime: currentTime,
                        EndTime: fixedStart,
                        Duration: gapDuration,
                        StartPercent: gapStartPercent,
                        WidthPercent: gapWidthPercent,
                        Color: null);

                    segments.Add(gap);
                    gaps.Add(gap);
                    totalGapDuration += gapDuration;
                    currentTime = fixedStart;
                }
                itemStart = currentTime;
            }
            else
            {
                itemStart = currentTime;
            }

            var itemEnd = itemStart + duration;
            var startPercent = (itemStart.TotalSeconds / DaySeconds) * 100.0;
            var widthPercent = (duration.TotalSeconds / DaySeconds) * 100.0;
            var color = !string.IsNullOrWhiteSpace(item.CustomColor)
                ? item.CustomColor
                : DefaultPalette[item.Index % DefaultPalette.Length];

            var block = new ScheduleTimelineSegment(
                IsGap: false,
                ItemIndex: item.Index,
                Title: item.Title,
                StartTime: itemStart,
                EndTime: itemEnd,
                Duration: duration,
                StartPercent: startPercent,
                WidthPercent: widthPercent,
                Color: color);

            segments.Add(block);
            scheduledBlocks.Add(block);
            totalScheduledDuration += duration;
            currentTime = itemEnd;
        }

        // Se ainda não atingiu o fim do dia (24h), adicionar folga restante
        if (currentTime < DayDuration)
        {
            var remainingGapDuration = DayDuration - currentTime;
            var gapStartPercent = (currentTime.TotalSeconds / DaySeconds) * 100.0;
            var gapWidthPercent = (remainingGapDuration.TotalSeconds / DaySeconds) * 100.0;

            var finalGap = new ScheduleTimelineSegment(
                IsGap: true,
                ItemIndex: null,
                Title: string.Empty,
                StartTime: currentTime,
                EndTime: DayDuration,
                Duration: remainingGapDuration,
                StartPercent: gapStartPercent,
                WidthPercent: gapWidthPercent,
                Color: null);

            segments.Add(finalGap);
            gaps.Add(finalGap);
            totalGapDuration += remainingGapDuration;
            currentTime = DayDuration;
        }

        // Detectar estouro de horário
        var overflowDuration = TimeSpan.Zero;
        var hasOverflow = false;
        var overflowMinutes = 0;

        if (currentTime > DayDuration || totalScheduledDuration > DayDuration)
        {
            hasOverflow = true;
            var maxEnd = currentTime > totalScheduledDuration ? currentTime : totalScheduledDuration;
            overflowDuration = maxEnd - DayDuration;
            overflowMinutes = (int)Math.Round(overflowDuration.TotalMinutes);
        }

        // Detectar se a grade está exatamente cheia (24h, sem folga, sem estouro)
        var isExact24Hours = !hasOverflow && totalGapDuration == TimeSpan.Zero && totalScheduledDuration == DayDuration;

        return new ScheduleTimelineResult(
            TotalScheduledDuration: totalScheduledDuration,
            TotalGapDuration: totalGapDuration,
            OverflowDuration: overflowDuration,
            HasOverflow: hasOverflow,
            OverflowMinutes: overflowMinutes,
            IsExact24Hours: isExact24Hours,
            Segments: segments,
            ScheduledBlocks: scheduledBlocks,
            Gaps: gaps);
    }

    public static ScheduleTimelineResult CalculateFromViewModels(IEnumerable<ProgramScheduleItemViewModel> items)
    {
        if (items == null)
        {
            return Calculate([]);
        }

        var inputs = items
            .OrderBy(i => i.Index)
            .Select(i =>
            {
                var duration = i.TargetDuration ?? TimeSpan.Zero;
                return new ScheduleTimelineItemInput(
                    i.Index,
                    !string.IsNullOrWhiteSpace(i.CustomTitle) ? i.CustomTitle : i.Name,
                    i.StartType,
                    i.StartTime,
                    duration);
            });

        return Calculate(inputs);
    }
}
