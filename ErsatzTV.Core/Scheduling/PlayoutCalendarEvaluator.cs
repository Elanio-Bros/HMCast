using System;
using System.Collections.Generic;
using System.Linq;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Scheduling;
using LanguageExt;
using static LanguageExt.Prelude;

namespace ErsatzTV.Core.Scheduling;

public class PlayoutCalendarEvaluator : IPlayoutCalendarEvaluator
{
    public IReadOnlyList<PlayoutWindow> GetActiveWindows(Playout playout, DateTimeOffset rangeStart, DateTimeOffset rangeEnd) =>
        PlayoutWindows.For(playout, rangeStart, rangeEnd);

    public bool IsPlayoutActive(Playout playout, DateTimeOffset currentTime)
    {
        if (playout is null || !playout.IsEnabled || playout.CompletedAt.HasValue)
        {
            return false;
        }

        DateTimeOffset dayStart = new DateTimeOffset(currentTime.Year, currentTime.Month, currentTime.Day, 0, 0, 0, currentTime.Offset);
        DateTimeOffset rangeStart = dayStart.AddDays(-1);
        DateTimeOffset rangeEnd = dayStart.AddDays(2);
        IReadOnlyList<PlayoutWindow> windows = PlayoutWindows.For(playout, rangeStart, rangeEnd);
        return windows.Any(w => w.Contains(currentTime));
    }

    public PlayoutRuntimeStatus GetPlayoutStatus(Playout playout, DateTimeOffset currentTime)
    {
        if (playout is null || !playout.IsEnabled)
        {
            return PlayoutRuntimeStatus.Disabled;
        }

        if (playout.CompletedAt.HasValue)
        {
            return PlayoutRuntimeStatus.OutOfPeriod;
        }

        // Janela local ao redor de currentTime preservando o offset original
        DateTimeOffset dayStart = new DateTimeOffset(currentTime.Year, currentTime.Month, currentTime.Day, 0, 0, 0, currentTime.Offset);
        DateTimeOffset checkStart = dayStart.AddDays(-1);
        DateTimeOffset checkEnd = dayStart.AddDays(2);
        IReadOnlyList<PlayoutWindow> windows = PlayoutWindows.For(playout, checkStart, checkEnd);

        if (windows.Any(w => w.Contains(currentTime)))
        {
            return PlayoutRuntimeStatus.ActiveInTransmission;
        }

        if (playout.CalendarMode == PlayoutCalendarMode.SempreAtivo)
        {
            // Se for SempreAtivo com janela diária, verifica se a janela de hoje ainda vai começar
            if (windows.Any(w => w.Start > currentTime && w.Start.Date == dayStart.Date))
            {
                return PlayoutRuntimeStatus.ScheduledFuture;
            }

            return PlayoutRuntimeStatus.OutOfPeriod;
        }

        if (playout.CalendarRules is null || playout.CalendarRules.Count == 0)
        {
            return PlayoutRuntimeStatus.ActiveInTransmission;
        }

        bool isSchedule = playout.ProgramScheduleId.HasValue ||
                          playout.ProgramSchedule != null ||
                          (playout.SourceKind == ProgramScheduleSourceKind.Schedule && playout.SourceId.HasValue);

        bool hasFuture = false;
        foreach (PlayoutCalendarRule rule in playout.CalendarRules)
        {
            // 1. Data com ano no futuro
            if (rule.StartDate.HasValue && currentTime < rule.StartDate.Value)
            {
                hasFuture = true;
                continue;
            }

            if (rule.EndDate.HasValue && currentTime > rule.EndDate.Value)
            {
                continue;
            }

            // 2. Dias da semana (Bitmask)
            var dayFlag = (CalendarDayOfWeek)(1 << (int)currentTime.DayOfWeek);
            bool dayMatches = (rule.DaysOfWeek & dayFlag) != 0;

            // 3. Faixa sazonal recorrente sem ano
            if (rule.RecurringStartMonth.HasValue && rule.RecurringStartDay.HasValue)
            {
                int startMonth = rule.RecurringStartMonth.Value;
                int startDay = rule.RecurringStartDay.Value;
                int endMonth = rule.RecurringEndMonth ?? startMonth;
                int endDay = rule.RecurringEndDay ?? startDay;

                DateTime start;
                DateTime end;
                bool wrapsYear = endMonth < startMonth || (endMonth == startMonth && endDay < startDay);
                if (wrapsYear)
                {
                    if (currentTime.Month <= endMonth)
                    {
                        start = new DateTime(currentTime.Year - 1, startMonth, startDay, 0, 0, 0);
                        end = new DateTime(currentTime.Year, endMonth, endDay, 23, 59, 59);
                    }
                    else
                    {
                        start = new DateTime(currentTime.Year, startMonth, startDay, 0, 0, 0);
                        end = new DateTime(currentTime.Year + 1, endMonth, endDay, 23, 59, 59);
                    }
                }
                else
                {
                    start = new DateTime(currentTime.Year, startMonth, startDay, 0, 0, 0);
                    end = new DateTime(currentTime.Year, endMonth, endDay, 23, 59, 59);
                }

                DateTime currentDt = new DateTime(currentTime.Year, currentTime.Month, currentTime.Day, currentTime.Hour, currentTime.Minute, currentTime.Second);

                if (currentDt < start)
                {
                    hasFuture = true;
                    continue;
                }

                if (currentDt > end)
                {
                    continue;
                }
            }

            // 4. Janela de horários diários no mesmo dia
            TimeSpan? dailyStart = isSchedule
                ? null
                : (playout.DailyStartTime ?? rule.DailyStartTime);

            if (dayMatches && dailyStart.HasValue && currentTime.TimeOfDay < dailyStart.Value)
            {
                hasFuture = true;
                continue;
            }
        }

        return hasFuture ? PlayoutRuntimeStatus.ScheduledFuture : PlayoutRuntimeStatus.OutOfPeriod;
    }

    public Option<Playout> SelectActivePlayout(IEnumerable<Playout> channelPlayouts, DateTimeOffset currentTime)
    {
        if (channelPlayouts is null)
        {
            return Option<Playout>.None;
        }

        List<Playout> active = channelPlayouts
            .Where(p => IsPlayoutActive(p, currentTime))
            .ToList();

        if (active.Count == 0)
        {
            return Option<Playout>.None;
        }

        // Prioridade de seleção: CustomRules > DateRange > RecurringAnnual > SpecificDaysOfWeek > AlwaysActive
        Playout selected = active
            .OrderByDescending(p => p.CalendarMode switch
            {
                PlayoutCalendarMode.DatasEspecificas => 3,
                PlayoutCalendarMode.DiasDaSemana => 2,
                _ => 1
            })
            .FirstOrDefault();

        return Optional(selected);
    }
}
