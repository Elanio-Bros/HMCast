using System;
using System.Collections.Generic;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Scheduling;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Core.Tests.Scheduling;

[TestFixture]
public class PlayoutCalendarEvaluatorTests
{
    private PlayoutCalendarEvaluator _evaluator;

    [SetUp]
    public void SetUp()
    {
        _evaluator = new PlayoutCalendarEvaluator();
    }

    [Test]
    public void Disabled_Playout_Should_Return_Disabled()
    {
        var playout = new Playout { IsEnabled = false };
        var status = _evaluator.GetPlayoutStatus(playout, DateTimeOffset.UtcNow);

        status.ShouldBe(PlayoutRuntimeStatus.Disabled);
        _evaluator.IsPlayoutActive(playout, DateTimeOffset.UtcNow).ShouldBeFalse();
    }

    [Test]
    public void AlwaysActive_Playout_Should_Return_ActiveInTransmission()
    {
        var playout = new Playout
        {
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.SempreAtivo
        };

        var status = _evaluator.GetPlayoutStatus(playout, DateTimeOffset.UtcNow);

        status.ShouldBe(PlayoutRuntimeStatus.ActiveInTransmission);
        _evaluator.IsPlayoutActive(playout, DateTimeOffset.UtcNow).ShouldBeTrue();
    }

    [Test]
    public void Playout_With_Future_StartDate_Should_Return_ScheduledFuture()
    {
        var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var playout = new Playout
        {
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DatasEspecificas,
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new()
                {
                    StartDate = new DateTimeOffset(2026, 7, 1, 0, 0, 0, TimeSpan.Zero),
                    EndDate = new DateTimeOffset(2026, 7, 31, 23, 59, 59, TimeSpan.Zero)
                }
            }
        };

        var status = _evaluator.GetPlayoutStatus(playout, now);
        status.ShouldBe(PlayoutRuntimeStatus.ScheduledFuture);
        _evaluator.IsPlayoutActive(playout, now).ShouldBeFalse();
    }

    [Test]
    public void Playout_With_Past_EndDate_Should_Return_OutOfPeriod()
    {
        var now = new DateTimeOffset(2026, 8, 1, 12, 0, 0, TimeSpan.Zero);
        var playout = new Playout
        {
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DatasEspecificas,
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new()
                {
                    StartDate = new DateTimeOffset(2026, 7, 1, 0, 0, 0, TimeSpan.Zero),
                    EndDate = new DateTimeOffset(2026, 7, 31, 23, 59, 59, TimeSpan.Zero)
                }
            }
        };

        var status = _evaluator.GetPlayoutStatus(playout, now);
        status.ShouldBe(PlayoutRuntimeStatus.OutOfPeriod);
        _evaluator.IsPlayoutActive(playout, now).ShouldBeFalse();
    }

    [Test]
    public void Playout_With_Active_DateRange_Should_Return_ActiveInTransmission()
    {
        var now = new DateTimeOffset(2026, 7, 15, 12, 0, 0, TimeSpan.Zero);
        var playout = new Playout
        {
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DatasEspecificas,
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new()
                {
                    StartDate = new DateTimeOffset(2026, 7, 1, 0, 0, 0, TimeSpan.Zero),
                    EndDate = new DateTimeOffset(2026, 7, 31, 23, 59, 59, TimeSpan.Zero),
                    DaysOfWeek = CalendarDayOfWeek.All
                }
            }
        };

        var status = _evaluator.GetPlayoutStatus(playout, now);
        status.ShouldBe(PlayoutRuntimeStatus.ActiveInTransmission);
        _evaluator.IsPlayoutActive(playout, now).ShouldBeTrue();
    }

    [Test]
    public void Playout_With_DayOfWeek_Mismatch_Should_Return_OutOfPeriod()
    {
        // 2026-07-15 foi uma Quarta-feira (Wednesday)
        var wednesday = new DateTimeOffset(2026, 7, 15, 12, 0, 0, TimeSpan.Zero);
        wednesday.DayOfWeek.ShouldBe(DayOfWeek.Wednesday);

        var playout = new Playout
        {
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DiasDaSemana,
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new()
                {
                    // Apenas finais de semana
                    DaysOfWeek = CalendarDayOfWeek.Saturday | CalendarDayOfWeek.Sunday
                }
            }
        };

        var status = _evaluator.GetPlayoutStatus(playout, wednesday);
        status.ShouldBe(PlayoutRuntimeStatus.OutOfPeriod);
    }

    [Test]
    public void Weekend_Rule_Should_Be_Active_On_Saturday_And_OutOfPeriod_On_Monday()
    {
        var playout = new Playout
        {
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DiasDaSemana,
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new()
                {
                    // Apenas finais de semana (Sábado e Domingo)
                    DaysOfWeek = CalendarDayOfWeek.Saturday | CalendarDayOfWeek.Sunday
                }
            }
        };

        // Sábado, 18 de Julho de 2026
        var saturday = new DateTimeOffset(2026, 7, 18, 14, 0, 0, TimeSpan.Zero);
        saturday.DayOfWeek.ShouldBe(DayOfWeek.Saturday);

        _evaluator.GetPlayoutStatus(playout, saturday).ShouldBe(PlayoutRuntimeStatus.ActiveInTransmission);
        _evaluator.IsPlayoutActive(playout, saturday).ShouldBeTrue();

        // Segunda-feira, 20 de Julho de 2026
        var monday = new DateTimeOffset(2026, 7, 20, 14, 0, 0, TimeSpan.Zero);
        monday.DayOfWeek.ShouldBe(DayOfWeek.Monday);

        _evaluator.GetPlayoutStatus(playout, monday).ShouldBe(PlayoutRuntimeStatus.OutOfPeriod);
        _evaluator.IsPlayoutActive(playout, monday).ShouldBeFalse();
    }

    [Test]
    public void RecurringAnnual_Rule_25_12_Without_Year_Should_Be_Active_On_Christmas_And_Future_Before_It()
    {
        var playout = new Playout
        {
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DatasEspecificas,
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new()
                {
                    // 25 de Dezembro, sem ano especificado (anual recorrente)
                    RecurringStartMonth = 12,
                    RecurringStartDay = 25,
                    RecurringEndMonth = 12,
                    RecurringEndDay = 25
                }
            }
        };

        // Ativo em 25/12/2026
        var christmas2026 = new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
        _evaluator.GetPlayoutStatus(playout, christmas2026).ShouldBe(PlayoutRuntimeStatus.ActiveInTransmission);
        _evaluator.IsPlayoutActive(playout, christmas2026).ShouldBeTrue();

        // Ativo também em 25/12/2027 (recorrência anual sem ano)
        var christmas2027 = new DateTimeOffset(2027, 12, 25, 18, 30, 0, TimeSpan.Zero);
        _evaluator.GetPlayoutStatus(playout, christmas2027).ShouldBe(PlayoutRuntimeStatus.ActiveInTransmission);
        _evaluator.IsPlayoutActive(playout, christmas2027).ShouldBeTrue();

        // Em 24/12/2026: véspera, portanto futuro programado
        var eve2026 = new DateTimeOffset(2026, 12, 24, 23, 0, 0, TimeSpan.Zero);
        _evaluator.GetPlayoutStatus(playout, eve2026).ShouldBe(PlayoutRuntimeStatus.ScheduledFuture);
        _evaluator.IsPlayoutActive(playout, eve2026).ShouldBeFalse();

        // Em 26/12/2026: já passou do período de vigência
        var afterChristmas2026 = new DateTimeOffset(2026, 12, 26, 1, 0, 0, TimeSpan.Zero);
        _evaluator.GetPlayoutStatus(playout, afterChristmas2026).ShouldBe(PlayoutRuntimeStatus.OutOfPeriod);
        _evaluator.IsPlayoutActive(playout, afterChristmas2026).ShouldBeFalse();
    }

    [Test]
    public void RecurringAnnual_Rule_Across_Year_Boundary_Should_Be_Active_In_January_And_December()
    {
        var playout = new Playout
        {
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DatasEspecificas,
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new()
                {
                    // De 15 de Dezembro a 15 de Janeiro (cruza virada de ano)
                    RecurringStartMonth = 12,
                    RecurringStartDay = 15,
                    RecurringEndMonth = 1,
                    RecurringEndDay = 15
                }
            }
        };

        var dec20 = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);
        _evaluator.GetPlayoutStatus(playout, dec20).ShouldBe(PlayoutRuntimeStatus.ActiveInTransmission);

        var jan10 = new DateTimeOffset(2027, 1, 10, 10, 0, 0, TimeSpan.Zero);
        _evaluator.GetPlayoutStatus(playout, jan10).ShouldBe(PlayoutRuntimeStatus.ActiveInTransmission);

        var feb1 = new DateTimeOffset(2027, 2, 1, 10, 0, 0, TimeSpan.Zero);
        _evaluator.GetPlayoutStatus(playout, feb1).ShouldBe(PlayoutRuntimeStatus.ScheduledFuture);
    }

    [Test]
    public void Playout_With_DailyTimeWindow_Should_Match_TimeOfDay()
    {
        // 14:30 UTC
        var now = new DateTimeOffset(2026, 7, 15, 14, 30, 0, TimeSpan.Zero);

        var playout = new Playout
        {
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DatasEspecificas,
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new()
                {
                    DailyStartTime = new TimeSpan(14, 0, 0),
                    DailyEndTime = new TimeSpan(18, 0, 0),
                    DaysOfWeek = CalendarDayOfWeek.All
                }
            }
        };

        var status = _evaluator.GetPlayoutStatus(playout, now);
        status.ShouldBe(PlayoutRuntimeStatus.ActiveInTransmission);

        // Fora da janela: 19:00 UTC
        var later = new DateTimeOffset(2026, 7, 15, 19, 0, 0, TimeSpan.Zero);
        _evaluator.GetPlayoutStatus(playout, later).ShouldBe(PlayoutRuntimeStatus.OutOfPeriod);
    }

    [Test]
    public void SelectActivePlayout_Should_Prioritize_Specific_Rules_Over_AlwaysActive()
    {
        var now = new DateTimeOffset(2026, 12, 25, 20, 0, 0, TimeSpan.Zero);

        var genericPlayout = new Playout
        {
            Id = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.SempreAtivo
        };

        var holidayPlayout = new Playout
        {
            Id = 2,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DatasEspecificas,
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new()
                {
                    StartDate = new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero),
                    EndDate = new DateTimeOffset(2026, 12, 26, 23, 59, 59, TimeSpan.Zero),
                    DaysOfWeek = CalendarDayOfWeek.All
                }
            }
        };

        var playouts = new List<Playout> { genericPlayout, holidayPlayout };
        var selected = _evaluator.SelectActivePlayout(playouts, now);

        selected.IsSome.ShouldBeTrue();
        foreach (Playout p in selected)
        {
            // O playout com regras customizadas tem maior especificidade e deve vencer o AlwaysActive
            p.Id.ShouldBe(2);
        }
    }

    [Test]
    public void SelectActivePlayout_Should_Prioritize_DateRange_Over_DayOfWeek_Over_AlwaysActive()
    {
        var saturday = new DateTimeOffset(2026, 7, 18, 12, 0, 0, TimeSpan.Zero);

        var alwaysActivePlayout = new Playout
        {
            Id = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.SempreAtivo
        };

        var dayOfWeekPlayout = new Playout
        {
            Id = 2,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DiasDaSemana,
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new() { DaysOfWeek = CalendarDayOfWeek.Saturday | CalendarDayOfWeek.Sunday }
            }
        };

        var dateRangePlayout = new Playout
        {
            Id = 3,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DatasEspecificas,
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new()
                {
                    StartDate = new DateTimeOffset(2026, 7, 18, 0, 0, 0, TimeSpan.Zero),
                    EndDate = new DateTimeOffset(2026, 7, 18, 23, 59, 59, TimeSpan.Zero)
                }
            }
        };

        // DateRange vs DayOfWeek vs AlwaysActive -> DateRange ganha
        var playouts = new List<Playout> { alwaysActivePlayout, dayOfWeekPlayout, dateRangePlayout };
        var selected = _evaluator.SelectActivePlayout(playouts, saturday);
        selected.IsSome.ShouldBeTrue();
        selected.Match(p => p.Id, () => 0).ShouldBe(3);

        // DayOfWeek vs AlwaysActive -> DayOfWeek ganha
        var playoutsWithoutDateRange = new List<Playout> { alwaysActivePlayout, dayOfWeekPlayout };
        var selectedDayOfWeek = _evaluator.SelectActivePlayout(playoutsWithoutDateRange, saturday);
        selectedDayOfWeek.IsSome.ShouldBeTrue();
        selectedDayOfWeek.Match(p => p.Id, () => 0).ShouldBe(2);
    }
}
