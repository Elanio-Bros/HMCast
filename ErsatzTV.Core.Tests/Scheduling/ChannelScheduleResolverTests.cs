using System;
using System.Collections.Generic;
using System.Linq;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Scheduling;
using ErsatzTV.Core.Scheduling;
using LanguageExt;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Core.Tests.Scheduling;

[TestFixture]
public class ChannelScheduleResolverTests
{
    [Test]
    public void ResolveActivePlayout_Should_Return_None_When_Channel_Playouts_Are_Null_Or_Empty()
    {
        var now = new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

        ChannelScheduleResolver.ResolveActivePlayout(null, now).IsNone.ShouldBeTrue();
        ChannelScheduleResolver.ResolveActivePlayout(new List<Playout>(), now).IsNone.ShouldBeTrue();
    }

    [Test]
    public void ResolveActivePlayout_Should_Return_None_When_No_Playout_Is_Active_At_Instant()
    {
        // Playout ativo apenas de Segunda a Sexta das 08:00 às 18:00
        var playout = CreateWeekdaysPlayout(id: 1, dailyStart: new TimeSpan(8, 0, 0), dailyEnd: new TimeSpan(18, 0, 0));

        // Sábado 2026-12-26 12:00
        var saturday = new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);
        Option<Playout> saturdayActive = ChannelScheduleResolver.ResolveActivePlayout(new[] { playout }, saturday);
        saturdayActive.IsNone.ShouldBeTrue();

        // Quarta-feira 2026-12-23 20:00 (fora da janela diária 08:00-18:00)
        var wednesdayNight = new DateTimeOffset(2026, 12, 23, 20, 0, 0, TimeSpan.Zero);
        Option<Playout> nightActive = ChannelScheduleResolver.ResolveActivePlayout(new[] { playout }, wednesdayNight);
        nightActive.IsNone.ShouldBeTrue();
    }

    [Test]
    public void ResolveActivePlayout_Should_Return_None_When_Playouts_Are_Disabled_Or_Completed()
    {
        var now = new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

        var disabledPlayout = CreateAlwaysActivePlayout(id: 1);
        disabledPlayout.IsEnabled = false;

        var completedPlayout = CreateAlwaysActivePlayout(id: 2);
        completedPlayout.CompletedAt = now.AddHours(-1);

        Option<Playout> result = ChannelScheduleResolver.ResolveActivePlayout(
            new[] { disabledPlayout, completedPlayout },
            now);

        result.IsNone.ShouldBeTrue();
    }

    [Test]
    public void ResolveActivePlayout_Level4_DateWithYear_Should_Beat_Level2_DayOfWeek_On_Thursday()
    {
        // Playout 1: Nível 2 (Dias da semana Seg-Sex, Loop)
        var level2Weekday = CreateWeekdaysPlayout(id: 1);

        // Playout 2: Nível 4 (24/12/2026, quinta-feira)
        var level4ChristmasEve = CreateDateWithYearPlayout(
            id: 2,
            start: new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero),
            end: new DateTimeOffset(2026, 12, 24, 23, 59, 59, TimeSpan.Zero));

        var playouts = new[] { level2Weekday, level4ChristmasEve };

        // 1. Em 2026-12-24 às 14:00 (quinta-feira), o nível 4 vence o nível 2
        var christmasEve = new DateTimeOffset(2026, 12, 24, 14, 0, 0, TimeSpan.Zero);
        Option<Playout> activeOnThursday = ChannelScheduleResolver.ResolveActivePlayout(playouts, christmasEve);
        activeOnThursday.IsSome.ShouldBeTrue();
        activeOnThursday.Match(p => p.Id, () => 0).ShouldBe(2);

        // 2. Em 2026-12-23 às 14:00 (quarta-feira), apenas o nível 2 está ativo
        var wednesday = new DateTimeOffset(2026, 12, 23, 14, 0, 0, TimeSpan.Zero);
        Option<Playout> activeOnWednesday = ChannelScheduleResolver.ResolveActivePlayout(playouts, wednesday);
        activeOnWednesday.IsSome.ShouldBeTrue();
        activeOnWednesday.Match(p => p.Id, () => 0).ShouldBe(1);
    }

    [Test]
    public void ResolveActivePlayout_PlayOnce_Should_Air_Before_Loop_On_Same_Level_And_Loop_Takes_Over_When_PlayOnce_Completes()
    {
        // No mesmo nível 2 (Seg-Sex):
        // Playout 1: Loop
        var loopPlayout = CreateWeekdaysPlayout(id: 1);
        loopPlayout.DeliveryMode = PlayoutDeliveryMode.Loop;

        // Playout 2: PlayOnce (não concluído)
        var playOncePlayout = CreateWeekdaysPlayout(id: 2);
        playOncePlayout.DeliveryMode = PlayoutDeliveryMode.PlayOnce;
        playOncePlayout.CompletedAt = null;

        var playouts = new[] { loopPlayout, playOncePlayout };
        var thursday = new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);

        // 1. Enquanto PlayOnce não foi concluído, PlayOnce vai ao ar antes do Loop
        Option<Playout> firstActive = ChannelScheduleResolver.ResolveActivePlayout(playouts, thursday);
        firstActive.IsSome.ShouldBeTrue();
        firstActive.Match(p => p.Id, () => 0).ShouldBe(2);

        // 2. Quando PlayOnce conclui (CompletedAt != null), ele sai da fila e o Loop assume
        playOncePlayout.CompletedAt = thursday;
        Option<Playout> activeAfterCompletion = ChannelScheduleResolver.ResolveActivePlayout(playouts, thursday);
        activeAfterCompletion.IsSome.ShouldBeTrue();
        activeAfterCompletion.Match(p => p.Id, () => 0).ShouldBe(1);
    }

    [Test]
    public void ResolveActivePlayout_PlayOnce_Completed_Should_Be_Excluded_From_Queue()
    {
        var playOncePlayout = CreateAlwaysActivePlayout(id: 10);
        playOncePlayout.DeliveryMode = PlayoutDeliveryMode.PlayOnce;
        playOncePlayout.CompletedAt = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);

        var now = new DateTimeOffset(2026, 11, 2, 0, 0, 0, TimeSpan.Zero);
        Option<Playout> result = ChannelScheduleResolver.ResolveActivePlayout(new[] { playOncePlayout }, now);
        result.IsNone.ShouldBeTrue();
    }

    [Test]
    public void ResolveActivePlayout_Multiple_PlayOnce_Should_Air_In_Creation_Order()
    {
        var playOnce1 = CreateWeekdaysPlayout(id: 10);
        playOnce1.DeliveryMode = PlayoutDeliveryMode.PlayOnce;

        var playOnce2 = CreateWeekdaysPlayout(id: 20);
        playOnce2.DeliveryMode = PlayoutDeliveryMode.PlayOnce;

        var loop = CreateWeekdaysPlayout(id: 30);
        loop.DeliveryMode = PlayoutDeliveryMode.Loop;

        var playouts = new[] { loop, playOnce2, playOnce1 };
        var tuesday = new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

        // 1. Menor Id PlayOnce (10) vai primeiro
        Option<Playout> first = ChannelScheduleResolver.ResolveActivePlayout(playouts, tuesday);
        first.Match(p => p.Id, () => 0).ShouldBe(10);

        // 2. Concluído o 10, o 20 vai ao ar
        playOnce1.CompletedAt = tuesday;
        Option<Playout> second = ChannelScheduleResolver.ResolveActivePlayout(playouts, tuesday);
        second.Match(p => p.Id, () => 0).ShouldBe(20);

        // 3. Concluído o 20, o Loop assume
        playOnce2.CompletedAt = tuesday;
        Option<Playout> third = ChannelScheduleResolver.ResolveActivePlayout(playouts, tuesday);
        third.Match(p => p.Id, () => 0).ShouldBe(30);
    }

    [Test]
    public void Resolve_Should_Compute_NextTransitionTime_Correctly_At_Window_End()
    {
        // Janela das 08:00 às 18:00
        var playout = CreateAlwaysActivePlayout(id: 1, dailyStart: new TimeSpan(8, 0, 0), dailyEnd: new TimeSpan(18, 0, 0));
        var at10Am = new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.Zero);

        ChannelScheduleResult result = ChannelScheduleResolver.Resolve(new[] { playout }, at10Am);

        result.ActivePlayout.IsSome.ShouldBeTrue();
        result.ActivePlayout.Match(p => p.Id, () => 0).ShouldBe(1);
        result.NextTransitionTime.ShouldNotBeNull();
        result.NextTransitionTime.Value.ShouldBe(new DateTimeOffset(2026, 12, 10, 18, 0, 0, TimeSpan.Zero));
    }

    [Test]
    public void Resolve_Should_Compute_NextTransitionTime_Correctly_When_Empty_Channel_Awaits_Playout()
    {
        // Janela das 08:00 às 18:00. Instante atual: 05:00
        var playout = CreateAlwaysActivePlayout(id: 1, dailyStart: new TimeSpan(8, 0, 0), dailyEnd: new TimeSpan(18, 0, 0));
        var at5Am = new DateTimeOffset(2026, 12, 10, 5, 0, 0, TimeSpan.Zero);

        ChannelScheduleResult result = ChannelScheduleResolver.Resolve(new[] { playout }, at5Am);

        result.ActivePlayout.IsNone.ShouldBeTrue();
        result.NextTransitionTime.ShouldNotBeNull();
        result.NextTransitionTime.Value.ShouldBe(new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero));
    }

    [Test]
    public void Resolve_Should_Compute_NextTransitionTime_When_Higher_Level_Preempts_Current()
    {
        // Playout 1: Nível 2 (Seg-Sex, 24h)
        var level2 = CreateWeekdaysPlayout(id: 1);

        // Playout 2: Nível 4 (24/12/2026 00:00 a 25/12/2026 00:00)
        var level4 = CreateDateWithYearPlayout(
            id: 2,
            start: new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero),
            end: new DateTimeOffset(2026, 12, 24, 23, 59, 59, TimeSpan.Zero));

        var atDec23Night = new DateTimeOffset(2026, 12, 23, 23, 0, 0, TimeSpan.Zero);
        ChannelScheduleResult result = ChannelScheduleResolver.Resolve(new[] { level2, level4 }, atDec23Night);

        result.ActivePlayout.Match(p => p.Id, () => 0).ShouldBe(1);
        result.NextTransitionTime.ShouldNotBeNull();
        result.NextTransitionTime.Value.ShouldBe(new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero));
    }

    [Test]
    public void GetEffectiveWindows_Lower_Level_Should_Have_Window_Suppressed_When_Higher_Level_Exists()
    {
        // Playout 1: Nível 2 (Seg-Sex, 08:00 às 18:00)
        var weekdayPlayout = CreateWeekdaysPlayout(
            id: 1,
            dailyStart: new TimeSpan(8, 0, 0),
            dailyEnd: new TimeSpan(18, 0, 0));

        // Playout 2: Nível 4 (24/12/2026, quinta-feira, o dia inteiro)
        var christmasEvePlayout = CreateDateWithYearPlayout(
            id: 2,
            start: new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero),
            end: new DateTimeOffset(2026, 12, 24, 23, 59, 59, TimeSpan.Zero));

        var playouts = new[] { weekdayPlayout, christmasEvePlayout };

        // Semana de 21/12/2026 (segunda) até 26/12/2026 (sábado)
        var rangeStart = new DateTimeOffset(2026, 12, 21, 0, 0, 0, TimeSpan.Zero);
        var rangeEnd = new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);

        IReadOnlyList<PlayoutWindow> effectiveWeekdayWindows = ChannelScheduleResolver.GetEffectiveWindows(
            weekdayPlayout,
            playouts,
            rangeStart,
            rangeEnd);

        // O playout de nível 2 deve ter 4 dias (Segunda 21, Terça 22, Quarta 23 e Sexta 25),
        // e a Quinta-feira 24/12 deve ter sido totalmente suprimida!
        effectiveWeekdayWindows.Count.ShouldBe(4);
        effectiveWeekdayWindows.Any(w => w.Start.Date == new DateTime(2026, 12, 24)).ShouldBeFalse();

        // O playout de nível 4 deve manter sua janela em 24/12
        IReadOnlyList<PlayoutWindow> effectiveChristmasWindows = ChannelScheduleResolver.GetEffectiveWindows(
            christmasEvePlayout,
            playouts,
            rangeStart,
            rangeEnd);

        effectiveChristmasWindows.Count.ShouldBe(1);
        effectiveChristmasWindows[0].Start.ShouldBe(new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero));
        effectiveChristmasWindows[0].End.ShouldBe(new DateTimeOffset(2026, 12, 25, 0, 0, 0, TimeSpan.Zero));
    }

    [Test]
    public void GetEffectiveWindows_Loop_Should_Have_Windows_Suppressed_By_PlayOnce_On_Same_Level()
    {
        var loopPlayout = CreateWeekdaysPlayout(
            id: 1,
            dailyStart: new TimeSpan(8, 0, 0),
            dailyEnd: new TimeSpan(18, 0, 0));
        loopPlayout.DeliveryMode = PlayoutDeliveryMode.Loop;

        var playOncePlayout = CreateWeekdaysPlayout(
            id: 2,
            dailyStart: new TimeSpan(8, 0, 0),
            dailyEnd: new TimeSpan(18, 0, 0));
        playOncePlayout.DeliveryMode = PlayoutDeliveryMode.PlayOnce;
        playOncePlayout.CompletedAt = null;

        var playouts = new[] { loopPlayout, playOncePlayout };

        var rangeStart = new DateTimeOffset(2026, 12, 21, 0, 0, 0, TimeSpan.Zero);
        var rangeEnd = new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);

        // 1. Enquanto PlayOnce não estiver concluído, o Loop tem suas janelas suprimidas pelo PlayOnce do mesmo nível
        IReadOnlyList<PlayoutWindow> loopWindowsBefore = ChannelScheduleResolver.GetEffectiveWindows(
            loopPlayout,
            playouts,
            rangeStart,
            rangeEnd);
        loopWindowsBefore.Count.ShouldBe(0);

        // 2. PlayOnce concluído não suprime mais o Loop
        playOncePlayout.CompletedAt = DateTimeOffset.UtcNow;
        IReadOnlyList<PlayoutWindow> loopWindowsAfter = ChannelScheduleResolver.GetEffectiveWindows(
            loopPlayout,
            playouts,
            rangeStart,
            rangeEnd);
        loopWindowsAfter.Count.ShouldBe(5);
    }

    [Test]
    public void SubtractWindows_Should_Handle_Partial_Overlap_And_Middle_Split()
    {
        // Janela fonte: 08:00 às 18:00
        var source = new[]
        {
            new PlayoutWindow(
                new DateTimeOffset(2026, 1, 1, 8, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 1, 1, 18, 0, 0, TimeSpan.Zero))
        };

        // Máscara que corta o meio: 12:00 às 14:00
        var masks = new[]
        {
            new PlayoutWindow(
                new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 1, 1, 14, 0, 0, TimeSpan.Zero))
        };

        IReadOnlyList<PlayoutWindow> result = ChannelScheduleResolver.SubtractWindows(source, masks);

        result.Count.ShouldBe(2);
        result[0].Start.ShouldBe(new DateTimeOffset(2026, 1, 1, 8, 0, 0, TimeSpan.Zero));
        result[0].End.ShouldBe(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));

        result[1].Start.ShouldBe(new DateTimeOffset(2026, 1, 1, 14, 0, 0, TimeSpan.Zero));
        result[1].End.ShouldBe(new DateTimeOffset(2026, 1, 1, 18, 0, 0, TimeSpan.Zero));
    }

    [Test]
    public void GetEffectiveWindows_PlayOnce_30Min_Should_Delay_Loop_Start_By_30Min()
    {
        var playOncePlayout = CreateAlwaysActivePlayout(id: 1);
        playOncePlayout.DeliveryMode = PlayoutDeliveryMode.PlayOnce;
        var start = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        playOncePlayout.CompletedAt = start.AddMinutes(30);

        var loopPlayout = CreateAlwaysActivePlayout(id: 2);
        loopPlayout.DeliveryMode = PlayoutDeliveryMode.Loop;

        var playouts = new[] { playOncePlayout, loopPlayout };
        var rangeEnd = start.AddDays(1);

        IReadOnlyList<PlayoutWindow> loopWindows = ChannelScheduleResolver.GetEffectiveWindows(
            loopPlayout,
            playouts,
            start,
            rangeEnd);

        loopWindows.Count.ShouldBe(1);
        loopWindows[0].Start.ShouldBe(new DateTimeOffset(2026, 6, 1, 12, 30, 0, TimeSpan.Zero));
        loopWindows[0].End.ShouldBe(rangeEnd);
    }

    [Test]
    public void GetEffectiveWindows_MonFri_Should_Be_Completely_Suppressed_On_24Dec_By_Specific_Date()
    {
        var monFriPlayout = CreateWeekdaysPlayout(id: 1);

        var christmasEvePlayout = new Playout
        {
            Id = 2,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DatasEspecificas,
            CalendarRules =
            [
                new PlayoutCalendarRule
                {
                    Index = 0,
                    StartDate = new DateTime(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc),
                    EndDate = new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc)
                }
            ]
        };

        var playouts = new[] { monFriPlayout, christmasEvePlayout };
        var rangeStart = new DateTimeOffset(2026, 12, 23, 0, 0, 0, TimeSpan.Zero);
        var rangeEnd = new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);

        IReadOnlyList<PlayoutWindow> monFriWindows = ChannelScheduleResolver.GetEffectiveWindows(
            monFriPlayout,
            playouts,
            rangeStart,
            rangeEnd);

        // Deve ter janelas para 23/12 (quarta) e 25/12 (sexta), mas NENHUMA janela para 24/12 (quinta)!
        monFriWindows.Any(w => w.Start < new DateTimeOffset(2026, 12, 25, 0, 0, 0, TimeSpan.Zero) &&
                               w.End > new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero)).ShouldBeFalse();
    }

    private static Playout CreateAlwaysActivePlayout(int id, TimeSpan? dailyStart = null, TimeSpan? dailyEnd = null) =>
        new()
        {
            Id = id,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.SempreAtivo,
            DailyStartTime = dailyStart,
            DailyEndTime = dailyEnd,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            CalendarRules = new List<PlayoutCalendarRule>()
        };

    private static Playout CreateWeekdaysPlayout(int id, TimeSpan? dailyStart = null, TimeSpan? dailyEnd = null) =>
        new()
        {
            Id = id,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DiasDaSemana,
            DailyStartTime = dailyStart,
            DailyEndTime = dailyEnd,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new()
                {
                    DaysOfWeek = CalendarDayOfWeek.Monday |
                                 CalendarDayOfWeek.Tuesday |
                                 CalendarDayOfWeek.Wednesday |
                                 CalendarDayOfWeek.Thursday |
                                 CalendarDayOfWeek.Friday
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
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new()
                {
                    StartDate = start,
                    EndDate = end,
                    DaysOfWeek = CalendarDayOfWeek.All
                }
            }
        };
}
