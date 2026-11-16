using System;
using System.Collections.Generic;
using System.Linq;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Filler;
using ErsatzTV.Core.Domain.Scheduling;
using ErsatzTV.Core.Scheduling;
using LanguageExt;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Core.Tests.Scheduling;

[TestFixture]
public class ChannelTimelineCalculatorTests
{
    [Test]
    public void Build_With_No_Playouts_Should_Return_Single_Gap()
    {
        var from = new DateTimeOffset(2026, 11, 16, 0, 0, 0, TimeSpan.Zero);
        var to = new DateTimeOffset(2026, 11, 19, 0, 0, 0, TimeSpan.Zero);

        IReadOnlyList<ChannelTimelineEntry> timeline = ChannelTimelineCalculator.Build(
            new List<Playout>(),
            new List<PlayoutItem>(),
            from,
            to);

        timeline.Count.ShouldBe(1);
        timeline[0].IsGap.ShouldBeTrue();
        timeline[0].PlayoutId.ShouldBeNull();
        timeline[0].Start.ShouldBe(from);
        timeline[0].Finish.ShouldBe(to);
    }

    [Test]
    public void Build_With_CortarNoHorario_Should_Cut_Item_At_WindowEnd()
    {
        var day = new DateTimeOffset(2026, 11, 16, 0, 0, 0, TimeSpan.Zero);
        var from = day;
        var to = day.AddDays(1);

        var playout = CreateWeekdaysPlayout(
            id: 1,
            dailyStart: TimeSpan.FromHours(14),
            dailyEnd: TimeSpan.FromHours(18));
        playout.WindowEndBehavior = PlayoutWindowEndBehavior.CortarNoHorario;

        var items = new List<PlayoutItem>
        {
            new()
            {
                Id = 101,
                PlayoutId = 1,
                Start = day.AddHours(17).UtcDateTime,
                Finish = day.AddHours(18).AddMinutes(30).UtcDateTime,
                FillerKind = FillerKind.None
            }
        };

        IReadOnlyList<ChannelTimelineEntry> timeline = ChannelTimelineCalculator.Build(
            new[] { playout },
            items,
            from,
            to);

        // A timeline deve conter:
        // Gap 00:00 - 17:00
        // Item 17:00 - 18:00 (cortado no fim da janela às 18:00!)
        // Gap 18:00 - 24:00
        var itemEntry = timeline.FirstOrDefault(e => !e.IsGap);
        itemEntry.ShouldNotBeNull();
        itemEntry.Start.ShouldBe(day.AddHours(17));
        itemEntry.Finish.ShouldBe(day.AddHours(18)); // Cortado em 18:00 e não 18:30

        var afterGap = timeline.FirstOrDefault(e => e.IsGap && e.Start == day.AddHours(18));
        afterGap.ShouldNotBeNull();
        afterGap.Finish.ShouldBe(to);
    }

    [Test]
    public void Build_With_TerminarItemAtual_Should_Allow_Item_To_Finish_If_No_Subsequent_Window()
    {
        var day = new DateTimeOffset(2026, 11, 16, 0, 0, 0, TimeSpan.Zero);
        var from = day;
        var to = day.AddDays(1);

        var playout = CreateWeekdaysPlayout(
            id: 1,
            dailyStart: TimeSpan.FromHours(14),
            dailyEnd: TimeSpan.FromHours(18));
        playout.WindowEndBehavior = PlayoutWindowEndBehavior.TerminarItemAtual;

        var items = new List<PlayoutItem>
        {
            new()
            {
                Id = 101,
                PlayoutId = 1,
                Start = day.AddHours(17).UtcDateTime,
                Finish = day.AddHours(18).AddMinutes(30).UtcDateTime,
                FillerKind = FillerKind.None
            }
        };

        IReadOnlyList<ChannelTimelineEntry> timeline = ChannelTimelineCalculator.Build(
            new[] { playout },
            items,
            from,
            to);

        var itemEntry = timeline.FirstOrDefault(e => !e.IsGap);
        itemEntry.ShouldNotBeNull();
        itemEntry.Start.ShouldBe(day.AddHours(17));
        itemEntry.Finish.ShouldBe(day.AddHours(18).AddMinutes(30)); // Corre até o fim natural

        var afterGap = timeline.FirstOrDefault(e => e.IsGap && e.Start == day.AddHours(18).AddMinutes(30));
        afterGap.ShouldNotBeNull();
        afterGap.Finish.ShouldBe(to);
    }

    [Test]
    public void Build_Consistency_And_No_Overlap_50_Sample_Points_Over_3_Days()
    {
        // 3 dias: Quinta-feira 2026-12-24 00:00 até Domingo 2026-12-27 00:00
        var from = new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero);
        var to = from.AddDays(3);

        // Playout 1: Nível 1 (Sempre Ativo, Loop)
        var p1 = CreateAlwaysActivePlayout(id: 1);

        // Playout 2: Nível 2 (Dias da Semana: Quinta e Sexta 14:00 às 18:00, CortarNoHorario)
        var p2 = new Playout
        {
            Id = 2,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DiasDaSemana,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            WindowEndBehavior = PlayoutWindowEndBehavior.CortarNoHorario,
            DailyStartTime = TimeSpan.FromHours(14),
            DailyEndTime = TimeSpan.FromHours(18),
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new()
                {
                    DaysOfWeek = CalendarDayOfWeek.Thursday | CalendarDayOfWeek.Friday,
                    DailyStartTime = TimeSpan.FromHours(14),
                    DailyEndTime = TimeSpan.FromHours(18)
                }
            }
        };

        // Playout 3: Nível 4 (Data Específica: 24/12/2026 dia inteiro)
        var p3 = CreateDateWithYearPlayout(
            id: 3,
            start: new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero),
            end: new DateTimeOffset(2026, 12, 24, 23, 59, 59, TimeSpan.Zero));

        var playouts = new List<Playout> { p1, p2, p3 };

        // Gerar itens para cada playout
        var allItems = new List<PlayoutItem>();

        // Itens de Playout 1: a cada 1 hora ao longo de 4 dias (p1_0 a p1_95)
        for (int h = -12; h < 96; h++)
        {
            DateTimeOffset itemStart = from.AddHours(h);
            allItems.Add(new PlayoutItem
            {
                Id = 1000 + h,
                PlayoutId = 1,
                Start = itemStart.UtcDateTime,
                Finish = itemStart.AddHours(1).UtcDateTime,
                CustomTitle = $"P1_Item_{h}",
                FillerKind = FillerKind.None
            });
        }

        // Itens de Playout 2: 14:00 às 18:30 na quinta (24) e sexta (25)
        for (int d = 0; d < 2; d++)
        {
            DateTimeOffset baseDay = from.AddDays(d);
            allItems.Add(new PlayoutItem
            {
                Id = 2000 + d * 2,
                PlayoutId = 2,
                Start = baseDay.AddHours(14).UtcDateTime,
                Finish = baseDay.AddHours(16).UtcDateTime,
                CustomTitle = $"P2_Day{d}_Item1",
                FillerKind = FillerKind.None
            });
            allItems.Add(new PlayoutItem
            {
                Id = 2000 + d * 2 + 1,
                PlayoutId = 2,
                Start = baseDay.AddHours(16).UtcDateTime,
                Finish = baseDay.AddHours(18).AddMinutes(30).UtcDateTime, // vai até 18:30 mas CortarNoHorario corta em 18:00
                CustomTitle = $"P2_Day{d}_Item2",
                FillerKind = FillerKind.None
            });
        }

        // Itens de Playout 3: a cada 2 horas no dia 24/12 (p3_0 a p3_11)
        for (int h = 0; h < 24; h += 2)
        {
            DateTimeOffset itemStart = from.AddHours(h);
            allItems.Add(new PlayoutItem
            {
                Id = 3000 + h,
                PlayoutId = 3,
                Start = itemStart.UtcDateTime,
                Finish = itemStart.AddHours(2).UtcDateTime,
                CustomTitle = $"P3_Item_{h}",
                FillerKind = FillerKind.None
            });
        }

        IReadOnlyList<ChannelTimelineEntry> timeline = ChannelTimelineCalculator.Build(
            playouts,
            allItems,
            from,
            to);

        timeline.Count.ShouldBeGreaterThan(0);

        // 1. Provar que não há itens sobrepostos e que formam uma partição contígua
        for (int i = 0; i < timeline.Count - 1; i++)
        {
            timeline[i].Finish.ShouldBe(timeline[i + 1].Start);
            timeline[i].Start.ShouldBeLessThan(timeline[i].Finish);
        }

        // 2. Amostra de 50 instantes uniformemente distribuídos ao longo dos 3 dias
        double totalMinutes = (to - from).TotalMinutes;
        var samplePoints = new List<DateTimeOffset>();
        for (int s = 0; s < 50; s++)
        {
            double minuteOffset = (s * totalMinutes / 50.0) + 13.5;
            samplePoints.Add(from.AddMinutes(minuteOffset));
        }

        int comparedCount = 0;
        foreach (DateTimeOffset instant in samplePoints)
        {
            // Na timeline do canal: exatamente um item ou gap deve cobrir instant
            var coveringEntries = timeline.Where(e => e.Start <= instant && e.Finish > instant).ToList();
            coveringEntries.Count.ShouldBe(1, $"Instant {instant:yyyy-MM-dd HH:mm:ss} deve ter exatamente 1 entrada");
            ChannelTimelineEntry timelineEntry = coveringEntries[0];

            // No resolvedor do streaming:
            Option<Playout> activePlayout = ChannelScheduleResolver.ResolveActivePlayout(playouts, instant);

            if (timelineEntry.IsGap)
            {
                // Lacuna: streaming resolver não tem playout ativo OU o playout ativo não tem item
                bool streamingHasNoActive = activePlayout.IsNone;
                bool streamingHasNoItem = activePlayout.Match(
                    p => !allItems.Any(i => i.PlayoutId == p.Id && i.StartOffset <= instant && i.FinishOffset > instant),
                    () => true);

                (streamingHasNoActive || streamingHasNoItem).ShouldBeTrue();
            }
            else
            {
                // Item ativo: o playout resolvido pelo streaming DEVE ser idêntico
                activePlayout.IsSome.ShouldBeTrue($"No instante {instant:yyyy-MM-dd HH:mm:ss}, streaming resolver deveria encontrar playout ativo");
                int expectedPlayoutId = activePlayout.Match(p => p.Id, () => 0);
                timelineEntry.PlayoutId.ShouldBe(expectedPlayoutId, $"No instante {instant:yyyy-MM-dd HH:mm:ss}, o playout da timeline deve ser igual ao do streaming resolver");

                timelineEntry.Item.ShouldNotBeNull();
                timelineEntry.Item.PlayoutId.ShouldBe(expectedPlayoutId);
                timelineEntry.Item.StartOffset.ShouldBeLessThanOrEqualTo(instant);
            }

            comparedCount++;
        }

        comparedCount.ShouldBe(50);
    }

    [Test]
    public void Mutation_Test_Naive_Union_Fails_Consistency()
    {
        // 3 dias com sobreposição de playouts
        var from = new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero);
        var to = from.AddDays(3);

        // Playout 1: Nível 1 (Sempre Ativo)
        var p1 = CreateAlwaysActivePlayout(id: 1);

        // Playout 3: Nível 4 (24/12 inteiro)
        var p3 = CreateDateWithYearPlayout(
            id: 3,
            start: new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero),
            end: new DateTimeOffset(2026, 12, 24, 23, 59, 59, TimeSpan.Zero));

        var playouts = new List<Playout> { p1, p3 };

        var allItems = new List<PlayoutItem>();
        // P1 tem itens no dia 24
        for (int h = 0; h < 24; h++)
        {
            allItems.Add(new PlayoutItem
            {
                Id = 1000 + h,
                PlayoutId = 1,
                Start = from.AddHours(h).UtcDateTime,
                Finish = from.AddHours(h + 1).UtcDateTime,
                CustomTitle = $"P1_Item_{h}"
            });
        }

        // P3 também tem itens no dia 24
        for (int h = 0; h < 24; h++)
        {
            allItems.Add(new PlayoutItem
            {
                Id = 3000 + h,
                PlayoutId = 3,
                Start = from.AddHours(h).UtcDateTime,
                Finish = from.AddHours(h + 1).UtcDateTime,
                CustomTitle = $"P3_Item_{h}"
            });
        }

        // 1. O resolvedor real NÃO gera sobreposição e escolhe P3 em 24/12
        IReadOnlyList<ChannelTimelineEntry> realTimeline = ChannelTimelineCalculator.Build(playouts, allItems, from, to);
        var instant = from.AddHours(10);
        var realCovering = realTimeline.Where(e => e.Start <= instant && e.Finish > instant).ToList();
        realCovering.Count.ShouldBe(1);
        realCovering[0].PlayoutId.ShouldBe(3); // P3 vence

        // 2. A união ingênua (SelectMany nos itens) GERA SOBREPOSIÇÃO e falha a consistência com o streaming
        IReadOnlyList<ChannelTimelineEntry> naiveTimeline = ChannelTimelineCalculator.BuildNaiveUnion(playouts, allItems, from, to);
        var naiveCovering = naiveTimeline.Where(e => e.Start <= instant && e.Finish > instant).ToList();

        // Prova de mutação (D14): A união ingênua tem 2 itens cobrindo o mesmo instante (falha no critério de sobreposição)
        naiveCovering.Count.ShouldBe(2);

        // Se uma implementação ingênua tentasse escolher cegamente o primeiro item, escolheria Playout 1 em vez de Playout 3
        int chosenNaivePlayoutId = naiveCovering[0].PlayoutId.Value;
        int streamingResolvedPlayoutId = ChannelScheduleResolver.ResolveActivePlayout(playouts, instant).Match(p => p.Id, () => 0);

        chosenNaivePlayoutId.ShouldNotBe(streamingResolvedPlayoutId, "A união ingênua escolhe o playout errado comparado ao resolvedor do streaming");
    }

    private static Playout CreateAlwaysActivePlayout(int id) =>
        new()
        {
            Id = id,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.SempreAtivo,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            WindowEndBehavior = PlayoutWindowEndBehavior.TerminarItemAtual,
            CalendarRules = new List<PlayoutCalendarRule>()
        };

    private static Playout CreateWeekdaysPlayout(int id, TimeSpan dailyStart, TimeSpan dailyEnd) =>
        new()
        {
            Id = id,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DiasDaSemana,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            WindowEndBehavior = PlayoutWindowEndBehavior.TerminarItemAtual,
            DailyStartTime = dailyStart,
            DailyEndTime = dailyEnd,
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new()
                {
                    DaysOfWeek = CalendarDayOfWeek.All,
                    DailyStartTime = dailyStart,
                    DailyEndTime = dailyEnd
                }
            }
        };

    private static Playout CreateDateWithYearPlayout(int id, DateTimeOffset start, DateTimeOffset end) =>
        new()
        {
            Id = id,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DatasEspecificas,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            WindowEndBehavior = PlayoutWindowEndBehavior.TerminarItemAtual,
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new()
                {
                    StartDate = start.Date,
                    EndDate = end.Date
                }
            }
        };
}
