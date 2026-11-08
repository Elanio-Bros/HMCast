using System;
using System.Collections.Generic;
using ErsatzTV.Application.ProgramSchedules;
using ErsatzTV.Core.Domain;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Tests.ProgramSchedules;

[TestFixture]
public class ScheduleTimelineCalculatorTests
{
    [Test]
    public void Calculate_Should_Detect_Full_24Hours_Schedule_Without_Gaps_Or_Overflow()
    {
        // 4 faixas de 6 horas cada = 24 horas exatas
        var items = new List<ScheduleTimelineItemInput>
        {
            new(0, "Madrugada", StartType.Dynamic, null, TimeSpan.FromHours(6)),
            new(1, "Manhã", StartType.Dynamic, null, TimeSpan.FromHours(6)),
            new(2, "Tarde", StartType.Dynamic, null, TimeSpan.FromHours(6)),
            new(3, "Noite", StartType.Dynamic, null, TimeSpan.FromHours(6))
        };

        var result = ScheduleTimelineCalculator.Calculate(items);

        result.ShouldNotBeNull();
        result.IsExact24Hours.ShouldBeTrue();
        result.HasOverflow.ShouldBeFalse();
        result.OverflowMinutes.ShouldBe(0);
        result.OverflowDuration.ShouldBe(TimeSpan.Zero);
        result.TotalGapDuration.ShouldBe(TimeSpan.Zero);
        result.TotalScheduledDuration.ShouldBe(TimeSpan.FromHours(24));
        result.Gaps.Count.ShouldBe(0);
        result.ScheduledBlocks.Count.ShouldBe(4);
        result.Segments.Count.ShouldBe(4);

        // Validar percentuais
        result.ScheduledBlocks[0].StartPercent.ShouldBe(0.0);
        result.ScheduledBlocks[0].WidthPercent.ShouldBe(25.0);
        result.ScheduledBlocks[1].StartPercent.ShouldBe(25.0);
        result.ScheduledBlocks[1].WidthPercent.ShouldBe(25.0);
        result.ScheduledBlocks[2].StartPercent.ShouldBe(50.0);
        result.ScheduledBlocks[2].WidthPercent.ShouldBe(25.0);
        result.ScheduledBlocks[3].StartPercent.ShouldBe(75.0);
        result.ScheduledBlocks[3].WidthPercent.ShouldBe(25.0);
    }

    [Test]
    public void Calculate_Should_Detect_And_Calculate_Gaps_Correctly()
    {
        // Item 0: das 00:00 às 04:00 (4 horas)
        // Item 1: fixo às 06:00 até 10:00 (4 horas) -> folga de 2h (120 min) entre 04:00 e 06:00
        // Item 2: fixo às 14:00 até 18:00 (4 horas) -> folga de 4h (240 min) entre 10:00 e 14:00
        // Folga final das 18:00 às 24:00 (6h = 360 min)
        // Total folgas: 120 + 240 + 360 = 720 min (12 horas)
        var items = new List<ScheduleTimelineItemInput>
        {
            new(0, "Madrugada", StartType.Dynamic, null, TimeSpan.FromHours(4)),
            new(1, "Manhã", StartType.Fixed, new TimeSpan(6, 0, 0), TimeSpan.FromHours(4)),
            new(2, "Tarde", StartType.Fixed, new TimeSpan(14, 0, 0), TimeSpan.FromHours(4))
        };

        var result = ScheduleTimelineCalculator.Calculate(items);

        result.ShouldNotBeNull();
        result.IsExact24Hours.ShouldBeFalse();
        result.HasOverflow.ShouldBeFalse();
        result.OverflowMinutes.ShouldBe(0);
        result.TotalScheduledDuration.ShouldBe(TimeSpan.FromHours(12));
        result.TotalGapDuration.ShouldBe(TimeSpan.FromHours(12));

        result.ScheduledBlocks.Count.ShouldBe(3);
        result.Gaps.Count.ShouldBe(3);
        result.Segments.Count.ShouldBe(6); // 3 blocos + 3 folgas intercaladas

        // Gap 1 (04:00 às 06:00)
        result.Gaps[0].StartTime.ShouldBe(new TimeSpan(4, 0, 0));
        result.Gaps[0].EndTime.ShouldBe(new TimeSpan(6, 0, 0));
        result.Gaps[0].DurationMinutes.ShouldBe(120);

        // Gap 2 (10:00 às 14:00)
        result.Gaps[1].StartTime.ShouldBe(new TimeSpan(10, 0, 0));
        result.Gaps[1].EndTime.ShouldBe(new TimeSpan(14, 0, 0));
        result.Gaps[1].DurationMinutes.ShouldBe(240);

        // Gap 3 (18:00 às 24:00)
        result.Gaps[2].StartTime.ShouldBe(new TimeSpan(18, 0, 0));
        result.Gaps[2].EndTime.ShouldBe(TimeSpan.FromHours(24));
        result.Gaps[2].DurationMinutes.ShouldBe(360);
    }

    [Test]
    public void Calculate_Should_Detect_Time_Overflow_When_Exceeding_24Hours()
    {
        // 2 itens totalizando 26 horas (estouro de 2 horas = 120 minutos)
        var items = new List<ScheduleTimelineItemInput>
        {
            new(0, "Bloco Longo 1", StartType.Dynamic, null, TimeSpan.FromHours(14)),
            new(1, "Bloco Longo 2", StartType.Dynamic, null, TimeSpan.FromHours(12))
        };

        var result = ScheduleTimelineCalculator.Calculate(items);

        result.ShouldNotBeNull();
        result.IsExact24Hours.ShouldBeFalse();
        result.HasOverflow.ShouldBeTrue();
        result.OverflowMinutes.ShouldBe(120);
        result.OverflowDuration.ShouldBe(TimeSpan.FromHours(2));
        result.TotalScheduledDuration.ShouldBe(TimeSpan.FromHours(26));
        result.TotalGapDuration.ShouldBe(TimeSpan.Zero);
        result.Gaps.Count.ShouldBe(0);
        result.ScheduledBlocks.Count.ShouldBe(2);
    }

    [Test]
    public void Calculate_With_Empty_Items_Should_Return_Full_Day_Gap()
    {
        var result = ScheduleTimelineCalculator.Calculate([]);

        result.ShouldNotBeNull();
        result.IsExact24Hours.ShouldBeFalse();
        result.HasOverflow.ShouldBeFalse();
        result.OverflowMinutes.ShouldBe(0);
        result.TotalScheduledDuration.ShouldBe(TimeSpan.Zero);
        result.TotalGapDuration.ShouldBe(TimeSpan.FromHours(24));
        result.Gaps.Count.ShouldBe(1);
        result.Gaps[0].DurationMinutes.ShouldBe(1440);
        result.Gaps[0].StartPercent.ShouldBe(0.0);
        result.Gaps[0].WidthPercent.ShouldBe(100.0);
        result.ScheduledBlocks.Count.ShouldBe(0);
    }

    [Test]
    public void CalculateFromViewModels_Should_Map_And_Compute_Accurately()
    {
        var viewModels = new List<ProgramScheduleItemViewModel>
        {
            new(
                Id: 1,
                Index: 0,
                StartType: StartType.Fixed,
                StartTime: new TimeSpan(0, 0, 0),
                FixedStartTimeBehavior: null,
                PlayoutMode: PlayoutMode.Duration,
                CollectionType: CollectionType.Collection,
                Collection: null,
                SmartCollection: null,
                Playlist: null,
                MediaItem: null,
                SearchTitle: null,
                SearchQuery: null,
                PlaybackOrder: PlaybackOrder.Shuffle,
                MarathonGroupBy: MarathonGroupBy.None,
                MarathonShuffleGroups: false,
                MarathonShuffleItems: false,
                FillWithGroupMode: FillWithGroupMode.None,
                CustomTitle: "Faixa 12h",
                GuideMode: GuideMode.Normal,
                PreferredAudioLanguageCode: null,
                PreferredAudioTitle: null,
                PreferredSubtitleLanguageCode: null,
                SubtitleMode: null)
            {
                TargetDuration = TimeSpan.FromHours(12)
            },
            new(
                Id: 2,
                Index: 1,
                StartType: StartType.Dynamic,
                StartTime: null,
                FixedStartTimeBehavior: null,
                PlayoutMode: PlayoutMode.Duration,
                CollectionType: CollectionType.Collection,
                Collection: null,
                SmartCollection: null,
                Playlist: null,
                MediaItem: null,
                SearchTitle: null,
                SearchQuery: null,
                PlaybackOrder: PlaybackOrder.Shuffle,
                MarathonGroupBy: MarathonGroupBy.None,
                MarathonShuffleGroups: false,
                MarathonShuffleItems: false,
                FillWithGroupMode: FillWithGroupMode.None,
                CustomTitle: "Faixa 12h Final",
                GuideMode: GuideMode.Normal,
                PreferredAudioLanguageCode: null,
                PreferredAudioTitle: null,
                PreferredSubtitleLanguageCode: null,
                SubtitleMode: null)
            {
                TargetDuration = TimeSpan.FromHours(12)
            }
        };

        var result = ScheduleTimelineCalculator.CalculateFromViewModels(viewModels);

        result.ShouldNotBeNull();
        result.IsExact24Hours.ShouldBeTrue();
        result.HasOverflow.ShouldBeFalse();
        result.TotalScheduledDuration.ShouldBe(TimeSpan.FromHours(24));
        result.ScheduledBlocks.Count.ShouldBe(2);
        result.Gaps.Count.ShouldBe(0);
        result.ScheduledBlocks[0].Title.ShouldBe("Faixa 12h");
        result.ScheduledBlocks[1].Title.ShouldBe("Faixa 12h Final");
    }
}
