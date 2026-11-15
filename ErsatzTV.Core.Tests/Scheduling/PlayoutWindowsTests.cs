using System;
using System.Collections.Generic;
using System.Linq;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Scheduling;
using ErsatzTV.Core.Scheduling;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Core.Tests.Scheduling;

[TestFixture]
public class PlayoutWindowsTests
{
    private IPlayoutCalendarEvaluator _evaluator;

    [SetUp]
    public void SetUp()
    {
        _evaluator = new PlayoutCalendarEvaluator();
    }

    [Test]
    public void Monday_To_Friday_With_Window_22_To_02_Should_Be_Active_Friday_23_Saturday_01_And_Inactive_Saturday_23()
    {
        // Playout ativo de Segunda a Sexta com janela noturna 22:00 às 02:00 (cruza meia-noite)
        var playout = new Playout
        {
            Id = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DiasDaSemana,
            DailyStartTime = new TimeSpan(22, 0, 0),
            DailyEndTime = new TimeSpan(2, 0, 0),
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

        // Range de Sexta-feira 2026-07-17 00:00 UTC até Domingo 2026-07-19 00:00 UTC
        var rangeStart = new DateTimeOffset(2026, 7, 17, 0, 0, 0, TimeSpan.Zero);
        var rangeEnd = new DateTimeOffset(2026, 7, 19, 0, 0, 0, TimeSpan.Zero);

        IReadOnlyList<PlayoutWindow> windows = PlayoutWindows.For(playout, rangeStart, rangeEnd);

        // Dentro de Sexta a Domingo, existem 2 janelas ativas:
        // 1. A continuação da Quinta-feira (que iniciou às 22:00 de Quinta e termina às 02:00 de Sexta)
        // 2. A iniciada na Sexta-feira às 22:00 (que vai até Sábado às 02:00)
        windows.Count.ShouldBe(2);

        PlayoutWindow thursdayCarryOver = windows[0];
        thursdayCarryOver.Start.ShouldBe(new DateTimeOffset(2026, 7, 17, 0, 0, 0, TimeSpan.Zero));
        thursdayCarryOver.End.ShouldBe(new DateTimeOffset(2026, 7, 17, 2, 0, 0, TimeSpan.Zero));

        PlayoutWindow fridayWindow = windows[1];
        fridayWindow.Start.ShouldBe(new DateTimeOffset(2026, 7, 17, 22, 0, 0, TimeSpan.Zero));
        fridayWindow.End.ShouldBe(new DateTimeOffset(2026, 7, 18, 2, 0, 0, TimeSpan.Zero));

        // 1. Sexta 23:00 está ativa
        var friday23 = new DateTimeOffset(2026, 7, 17, 23, 0, 0, TimeSpan.Zero);
        fridayWindow.Contains(friday23).ShouldBeTrue();
        _evaluator.IsPlayoutActive(playout, friday23).ShouldBeTrue();

        // 2. Sábado 01:00 está ativa (pertence à transmissão iniciada na sexta)
        var saturday01 = new DateTimeOffset(2026, 7, 18, 1, 0, 0, TimeSpan.Zero);
        fridayWindow.Contains(saturday01).ShouldBeTrue();
        _evaluator.IsPlayoutActive(playout, saturday01).ShouldBeTrue();

        // 3. Sábado 02:00 NÃO está ativa (limite exato do fim exclusivo [Start, End))
        var saturday02 = new DateTimeOffset(2026, 7, 18, 2, 0, 0, TimeSpan.Zero);
        fridayWindow.Contains(saturday02).ShouldBeFalse();
        _evaluator.IsPlayoutActive(playout, saturday02).ShouldBeFalse();

        // 4. Sábado 23:00 NÃO está ativa (sábado não é dia configurado)
        var saturday23 = new DateTimeOffset(2026, 7, 18, 23, 0, 0, TimeSpan.Zero);
        windows.Any(w => w.Contains(saturday23)).ShouldBeFalse();
        _evaluator.IsPlayoutActive(playout, saturday23).ShouldBeFalse();
    }

    [Test]
    public void Date_With_Year_Should_Be_Active_Only_In_2026_And_Without_Year_Should_Repeat_In_2027()
    {
        // Playout A: Data específica COM ano (válido apenas em Outubro de 2026)
        var playoutWithYear = new Playout
        {
            Id = 10,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DatasEspecificas,
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new()
                {
                    StartDate = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero),
                    EndDate = new DateTimeOffset(2026, 10, 31, 23, 59, 59, TimeSpan.Zero)
                }
            }
        };

        // Playout B: Data específica SEM ano (anual recorrente em Outubro)
        var playoutWithoutYear = new Playout
        {
            Id = 20,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DatasEspecificas,
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new()
                {
                    RecurringStartMonth = 10,
                    RecurringStartDay = 1,
                    RecurringEndMonth = 10,
                    RecurringEndDay = 31
                }
            }
        };

        var oct15_2026 = new DateTimeOffset(2026, 10, 15, 12, 0, 0, TimeSpan.Zero);
        var oct15_2027 = new DateTimeOffset(2027, 10, 15, 12, 0, 0, TimeSpan.Zero);

        // Em 2026: Ambos devem estar ativos
        _evaluator.IsPlayoutActive(playoutWithYear, oct15_2026).ShouldBeTrue();
        _evaluator.IsPlayoutActive(playoutWithoutYear, oct15_2026).ShouldBeTrue();

        var windows2026A = PlayoutWindows.For(playoutWithYear, new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero));
        windows2026A.Count.ShouldBe(1);
        windows2026A[0].Contains(oct15_2026).ShouldBeTrue();

        var windows2026B = PlayoutWindows.For(playoutWithoutYear, new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero));
        windows2026B.Count.ShouldBe(1);
        windows2026B[0].Contains(oct15_2026).ShouldBeTrue();

        // Em 2027: Apenas o playout sem ano repete; o com ano fica inativo
        _evaluator.IsPlayoutActive(playoutWithYear, oct15_2027).ShouldBeFalse();
        _evaluator.IsPlayoutActive(playoutWithoutYear, oct15_2027).ShouldBeTrue();

        var windows2027A = PlayoutWindows.For(playoutWithYear, new DateTimeOffset(2027, 10, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2027, 11, 1, 0, 0, 0, TimeSpan.Zero));
        windows2027A.Count.ShouldBe(0);

        var windows2027B = PlayoutWindows.For(playoutWithoutYear, new DateTimeOffset(2027, 10, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2027, 11, 1, 0, 0, 0, TimeSpan.Zero));
        windows2027B.Count.ShouldBe(1);
        windows2027B[0].Contains(oct15_2027).ShouldBeTrue();
    }

    [Test]
    public void Recurring_Date_20_12_To_05_01_Across_Year_Boundary_Should_Be_Continuous_And_Active_In_Both_Years()
    {
        // 20/12 a 05/01 sem ano (cruza a virada de ano)
        var playout = new Playout
        {
            Id = 30,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DatasEspecificas,
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new()
                {
                    RecurringStartMonth = 12,
                    RecurringStartDay = 20,
                    RecurringEndMonth = 1,
                    RecurringEndDay = 5
                }
            }
        };

        var rangeStart = new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.Zero);
        var rangeEnd = new DateTimeOffset(2027, 1, 15, 0, 0, 0, TimeSpan.Zero);

        IReadOnlyList<PlayoutWindow> windows = PlayoutWindows.For(playout, rangeStart, rangeEnd);
        windows.Count.ShouldBe(1);

        // Deve formar uma janela única e contínua de 2026-12-20 00:00:00 até 2027-01-06 00:00:00 (fim exclusivo do dia 5)
        PlayoutWindow window = windows[0];
        window.Start.ShouldBe(new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero));
        window.End.ShouldBe(new DateTimeOffset(2027, 1, 6, 0, 0, 0, TimeSpan.Zero));

        // Ativo em 20/12 às 00:00
        _evaluator.IsPlayoutActive(playout, new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero)).ShouldBeTrue();

        // Ativo em 31/12 às 23:59:59
        _evaluator.IsPlayoutActive(playout, new DateTimeOffset(2026, 12, 31, 23, 59, 59, TimeSpan.Zero)).ShouldBeTrue();

        // Ativo em 01/01 às 00:00:00
        _evaluator.IsPlayoutActive(playout, new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero)).ShouldBeTrue();

        // Ativo em 05/01 às 23:59:59
        _evaluator.IsPlayoutActive(playout, new DateTimeOffset(2027, 1, 5, 23, 59, 59, TimeSpan.Zero)).ShouldBeTrue();

        // Fim exclusivo: 06/01 às 00:00:00 NÃO pertence ao intervalo
        _evaluator.IsPlayoutActive(playout, new DateTimeOffset(2027, 1, 6, 0, 0, 0, TimeSpan.Zero)).ShouldBeFalse();
        window.Contains(new DateTimeOffset(2027, 1, 6, 0, 0, 0, TimeSpan.Zero)).ShouldBeFalse();

        // Antes de 20/12: 19/12 às 23:59:59 NÃO pertence
        _evaluator.IsPlayoutActive(playout, new DateTimeOffset(2026, 12, 19, 23, 59, 59, TimeSpan.Zero)).ShouldBeFalse();
    }

    [Test]
    public void Exclusive_End_Boundary_Exact_Time_Should_Not_Belong_To_Interval()
    {
        // Janela diária 14:00 às 18:00
        var playout = new Playout
        {
            Id = 40,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.SempreAtivo,
            DailyStartTime = new TimeSpan(14, 0, 0),
            DailyEndTime = new TimeSpan(18, 0, 0)
        };

        var rangeStart = new DateTimeOffset(2026, 7, 15, 0, 0, 0, TimeSpan.Zero);
        var rangeEnd = new DateTimeOffset(2026, 7, 16, 0, 0, 0, TimeSpan.Zero);

        IReadOnlyList<PlayoutWindow> windows = PlayoutWindows.For(playout, rangeStart, rangeEnd);
        windows.Count.ShouldBe(1);

        PlayoutWindow window = windows[0];
        window.Start.ShouldBe(new DateTimeOffset(2026, 7, 15, 14, 0, 0, TimeSpan.Zero));
        window.End.ShouldBe(new DateTimeOffset(2026, 7, 15, 18, 0, 0, TimeSpan.Zero));

        // 17:59:59.999 está dentro
        var justBeforeEnd = new DateTimeOffset(2026, 7, 15, 17, 59, 59, 999, TimeSpan.Zero);
        window.Contains(justBeforeEnd).ShouldBeTrue();
        _evaluator.IsPlayoutActive(playout, justBeforeEnd).ShouldBeTrue();

        // 18:00:00.000 é o limite exato do fim exclusivo [Start, End) e NÃO está dentro
        var exactEnd = new DateTimeOffset(2026, 7, 15, 18, 0, 0, 0, TimeSpan.Zero);
        window.Contains(exactEnd).ShouldBeFalse();
        _evaluator.IsPlayoutActive(playout, exactEnd).ShouldBeFalse();
    }

    [Test]
    public void AlwaysActive_Without_Daily_Window_Should_Return_Continuous_Interval()
    {
        // Modo SempreAtivo sem janela diária = intervalo contínuo completo [rangeStart, rangeEnd)
        var playout = new Playout
        {
            Id = 50,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.SempreAtivo,
            DailyStartTime = null,
            DailyEndTime = null
        };

        var rangeStart = new DateTimeOffset(2026, 3, 1, 10, 30, 0, TimeSpan.Zero);
        var rangeEnd = new DateTimeOffset(2026, 3, 20, 18, 45, 0, TimeSpan.Zero);

        IReadOnlyList<PlayoutWindow> windows = PlayoutWindows.For(playout, rangeStart, rangeEnd);
        windows.Count.ShouldBe(1);
        windows[0].Start.ShouldBe(rangeStart);
        windows[0].End.ShouldBe(rangeEnd);
        windows[0].Duration.ShouldBe(rangeEnd - rangeStart);

        _evaluator.IsPlayoutActive(playout, rangeStart).ShouldBeTrue();
        _evaluator.IsPlayoutActive(playout, rangeStart.AddHours(100)).ShouldBeTrue();
        _evaluator.IsPlayoutActive(playout, rangeEnd.AddSeconds(-1)).ShouldBeTrue();
        _evaluator.GetPlayoutStatus(playout, rangeStart).ShouldBe(PlayoutRuntimeStatus.ActiveInTransmission);
    }

    [Test]
    public void Playout_With_Schedule_SourceKind_Should_Ignore_Daily_Window()
    {
        // Origem Schedule com janela diária configurada: a janela diária DEVE ser ignorada
        var schedulePlayout = new Playout
        {
            Id = 60,
            IsEnabled = true,
            SourceKind = ProgramScheduleSourceKind.Schedule,
            ProgramScheduleId = 1,
            CalendarMode = PlayoutCalendarMode.SempreAtivo,
            DailyStartTime = new TimeSpan(14, 0, 0),
            DailyEndTime = new TimeSpan(18, 0, 0)
        };

        var rangeStart = new DateTimeOffset(2026, 5, 1, 0, 0, 0, TimeSpan.Zero);
        var rangeEnd = new DateTimeOffset(2026, 5, 3, 0, 0, 0, TimeSpan.Zero);

        IReadOnlyList<PlayoutWindow> windows = PlayoutWindows.For(schedulePlayout, rangeStart, rangeEnd);

        // Deve ignorar a janela diária e cobrir o intervalo inteiro continuamente
        windows.Count.ShouldBe(1);
        windows[0].Start.ShouldBe(rangeStart);
        windows[0].End.ShouldBe(rangeEnd);

        // Ativo às 08:00 (que estaria fora se a janela de 14:00 às 18:00 não fosse ignorada)
        var morning = new DateTimeOffset(2026, 5, 1, 8, 0, 0, TimeSpan.Zero);
        windows[0].Contains(morning).ShouldBeTrue();
        _evaluator.IsPlayoutActive(schedulePlayout, morning).ShouldBeTrue();

        // Ativo às 21:00
        var night = new DateTimeOffset(2026, 5, 1, 21, 0, 0, TimeSpan.Zero);
        windows[0].Contains(night).ShouldBeTrue();
        _evaluator.IsPlayoutActive(schedulePlayout, night).ShouldBeTrue();
    }

    [Test]
    public void Disabled_And_Completed_Playouts_Should_Return_Empty_Windows()
    {
        var disabledPlayout = new Playout
        {
            Id = 70,
            IsEnabled = false,
            CalendarMode = PlayoutCalendarMode.SempreAtivo
        };

        var completedPlayout = new Playout
        {
            Id = 71,
            IsEnabled = true,
            CompletedAt = DateTimeOffset.UtcNow.AddHours(-1),
            CalendarMode = PlayoutCalendarMode.SempreAtivo
        };

        var rangeStart = DateTimeOffset.UtcNow;
        var rangeEnd = rangeStart.AddDays(2);

        PlayoutWindows.For(disabledPlayout, rangeStart, rangeEnd).ShouldBeEmpty();
        _evaluator.IsPlayoutActive(disabledPlayout, rangeStart).ShouldBeFalse();
        _evaluator.GetPlayoutStatus(disabledPlayout, rangeStart).ShouldBe(PlayoutRuntimeStatus.Disabled);

        PlayoutWindows.For(completedPlayout, rangeStart, rangeEnd).ShouldBeEmpty();
        _evaluator.IsPlayoutActive(completedPlayout, rangeStart).ShouldBeFalse();
        _evaluator.GetPlayoutStatus(completedPlayout, rangeStart).ShouldBe(PlayoutRuntimeStatus.OutOfPeriod);
    }

    [Test]
    public void Evaluator_GetActiveWindows_Should_Delegate_To_PlayoutWindows_For()
    {
        var playout = new Playout
        {
            Id = 80,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.SempreAtivo
        };

        var start = DateTimeOffset.UtcNow;
        var end = start.AddDays(1);

        IReadOnlyList<PlayoutWindow> fromEvaluator = _evaluator.GetActiveWindows(playout, start, end);
        IReadOnlyList<PlayoutWindow> fromStatic = PlayoutWindows.For(playout, start, end);

        fromEvaluator.Count.ShouldBe(fromStatic.Count);
        fromEvaluator[0].Start.ShouldBe(fromStatic[0].Start);
        fromEvaluator[0].End.ShouldBe(fromStatic[0].End);
    }
}
