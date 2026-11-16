using System;
using System.Collections.Generic;
using System.Linq;
using ErsatzTV.Core.Domain;

namespace ErsatzTV.Core.Scheduling;

public static class PlayoutWindows
{
    /// <summary>
    /// Retorna os intervalos em que o playout está ativo dentro do período [rangeStart, rangeEnd),
    /// respeitando o modo de calendário, dias da semana, datas com ou sem ano, janela diária e fim exclusivo.
    /// </summary>
    public static IReadOnlyList<PlayoutWindow> For(
        Playout playout,
        DateTimeOffset rangeStart,
        DateTimeOffset rangeEnd)
    {
        if (playout is null || !playout.IsEnabled || (playout.CompletedAt.HasValue && playout.CompletedAt.Value <= rangeStart) || rangeStart >= rangeEnd)
        {
            return Array.Empty<PlayoutWindow>();
        }

        bool isSchedule = playout.ProgramScheduleId.HasValue ||
                          playout.ProgramSchedule != null ||
                          (playout.SourceKind == ProgramScheduleSourceKind.Schedule && playout.SourceId.HasValue);

        TimeSpan? playoutDailyStart = isSchedule ? null : playout.DailyStartTime;
        TimeSpan? playoutDailyEnd = isSchedule ? null : playout.DailyEndTime;
        bool hasPlayoutDailyWindow = playoutDailyStart.HasValue && playoutDailyEnd.HasValue && playoutDailyStart != playoutDailyEnd;

        TimeSpan offset = rangeStart.Offset;
        var rawWindows = new List<PlayoutWindow>();

        DateTime startDay = new DateTime(rangeStart.Year, rangeStart.Month, rangeStart.Day).AddDays(-1);
        DateTime endDay = new DateTime(rangeEnd.Year, rangeEnd.Month, rangeEnd.Day).AddDays(1);

        switch (playout.CalendarMode)
        {
            case PlayoutCalendarMode.SempreAtivo:
            {
                if (!hasPlayoutDailyWindow)
                {
                    // Modo SempreAtivo sem janela diária = intervalo contínuo
                    return TrimToCompletedAt(new[] { new PlayoutWindow(rangeStart, rangeEnd) }, playout.CompletedAt);
                }

                // SempreAtivo com janela diária
                GenerateDailyWindows(
                    playoutDailyStart.Value,
                    playoutDailyEnd.Value,
                    rangeStart,
                    rangeEnd,
                    offset,
                    rawWindows);

                return TrimToCompletedAt(MergeWindows(rawWindows), playout.CompletedAt);
            }

            case PlayoutCalendarMode.DiasDaSemana:
            {
                if (playout.CalendarRules is null || playout.CalendarRules.Count == 0)
                {
                    return Array.Empty<PlayoutWindow>();
                }

                foreach (PlayoutCalendarRule rule in playout.CalendarRules)
                {
                    TimeSpan? dailyStart = isSchedule ? null : (playout.DailyStartTime ?? rule.DailyStartTime);
                    TimeSpan? dailyEnd = isSchedule ? null : (playout.DailyEndTime ?? rule.DailyEndTime);
                    bool hasRuleDailyWindow = dailyStart.HasValue && dailyEnd.HasValue && dailyStart != dailyEnd;

                    for (DateTime day = startDay; day <= endDay; day = day.AddDays(1))
                    {
                        var dayFlag = (CalendarDayOfWeek)(1 << (int)day.DayOfWeek);
                        if ((rule.DaysOfWeek & dayFlag) == 0)
                        {
                            continue;
                        }

                        AddDayWindow(
                            day,
                            hasRuleDailyWindow,
                            dailyStart,
                            dailyEnd,
                            rangeStart,
                            rangeEnd,
                            offset,
                            rawWindows);
                    }
                }

                return TrimToCompletedAt(MergeWindows(rawWindows), playout.CompletedAt);
            }

            case PlayoutCalendarMode.DatasEspecificas:
            {
                if (playout.CalendarRules is null || playout.CalendarRules.Count == 0)
                {
                    return Array.Empty<PlayoutWindow>();
                }

                foreach (PlayoutCalendarRule rule in playout.CalendarRules)
                {
                    TimeSpan? dailyStart = isSchedule ? null : (playout.DailyStartTime ?? rule.DailyStartTime);
                    TimeSpan? dailyEnd = isSchedule ? null : (playout.DailyEndTime ?? rule.DailyEndTime);
                    bool hasRuleDailyWindow = dailyStart.HasValue && dailyEnd.HasValue && dailyStart != dailyEnd;

                    // Caso A: Regra Com Ano
                    if (rule.StartDate.HasValue || rule.EndDate.HasValue)
                    {
                        DateTimeOffset sDate = rule.StartDate ?? DateTimeOffset.MinValue;
                        DateTimeOffset rawEndDate = rule.EndDate ?? DateTimeOffset.MaxValue;
                        DateTimeOffset eDate;

                        if (rawEndDate != DateTimeOffset.MaxValue)
                        {
                            if (rawEndDate.TimeOfDay >= TimeSpan.FromMinutes(23 * 60 + 59) ||
                                (rawEndDate.TimeOfDay == TimeSpan.Zero && rawEndDate >= sDate))
                            {
                                DateTime rawDay = new DateTime(rawEndDate.Year, rawEndDate.Month, rawEndDate.Day).AddDays(1);
                                eDate = new DateTimeOffset(rawDay, rawEndDate.Offset);
                            }
                            else
                            {
                                eDate = rawEndDate;
                            }
                        }
                        else
                        {
                            eDate = rawEndDate;
                        }

                        if (eDate <= sDate)
                        {
                            continue;
                        }

                        bool hasDayOfWeekFilter = rule.DaysOfWeek != CalendarDayOfWeek.All && rule.DaysOfWeek != CalendarDayOfWeek.None;

                        if (!hasRuleDailyWindow && !hasDayOfWeekFilter)
                        {
                            DateTimeOffset clippedStart = sDate < rangeStart ? rangeStart : sDate;
                            DateTimeOffset clippedEnd = eDate > rangeEnd ? rangeEnd : eDate;
                            if (clippedStart < clippedEnd)
                            {
                                rawWindows.Add(new PlayoutWindow(clippedStart, clippedEnd));
                            }
                        }
                        else
                        {
                            DateTime iterStart = sDate > rangeStart ? new DateTime(sDate.Year, sDate.Month, sDate.Day).AddDays(-1) : startDay;
                            DateTime iterEnd = eDate < rangeEnd ? new DateTime(eDate.Year, eDate.Month, eDate.Day).AddDays(1) : endDay;

                            for (DateTime day = iterStart; day <= iterEnd; day = day.AddDays(1))
                            {
                                if (hasDayOfWeekFilter)
                                {
                                    var dayFlag = (CalendarDayOfWeek)(1 << (int)day.DayOfWeek);
                                    if ((rule.DaysOfWeek & dayFlag) == 0)
                                    {
                                        continue;
                                    }
                                }

                                AddDayWindow(
                                    day,
                                    hasRuleDailyWindow,
                                    dailyStart,
                                    dailyEnd,
                                    sDate > rangeStart ? sDate : rangeStart,
                                    eDate < rangeEnd ? eDate : rangeEnd,
                                    offset,
                                    rawWindows);
                            }
                        }
                    }
                    // Caso B: Regra Sem Ano (recorrente)
                    else if (rule.RecurringStartMonth.HasValue && rule.RecurringStartDay.HasValue)
                    {
                        int sMonth = rule.RecurringStartMonth.Value;
                        int sDay = rule.RecurringStartDay.Value;
                        int eMonth = rule.RecurringEndMonth ?? sMonth;
                        int eDay = rule.RecurringEndDay ?? sDay;

                        bool hasDayOfWeekFilter = rule.DaysOfWeek != CalendarDayOfWeek.All && rule.DaysOfWeek != CalendarDayOfWeek.None;

                        for (DateTime day = startDay; day <= endDay; day = day.AddDays(1))
                        {
                            if (!DayMatchesRecurring(day, sMonth, sDay, eMonth, eDay))
                            {
                                continue;
                            }

                            if (hasDayOfWeekFilter)
                            {
                                var dayFlag = (CalendarDayOfWeek)(1 << (int)day.DayOfWeek);
                                if ((rule.DaysOfWeek & dayFlag) == 0)
                                {
                                    continue;
                                }
                            }

                            AddDayWindow(
                                day,
                                hasRuleDailyWindow,
                                dailyStart,
                                dailyEnd,
                                rangeStart,
                                rangeEnd,
                                offset,
                                rawWindows);
                        }
                    }
                    // Caso C: Regra sem especificação de data (aplica janela diária e/ou dias da semana)
                    else
                    {
                        bool hasDayOfWeekFilter = rule.DaysOfWeek != CalendarDayOfWeek.All && rule.DaysOfWeek != CalendarDayOfWeek.None;

                        for (DateTime day = startDay; day <= endDay; day = day.AddDays(1))
                        {
                            if (hasDayOfWeekFilter)
                            {
                                var dayFlag = (CalendarDayOfWeek)(1 << (int)day.DayOfWeek);
                                if ((rule.DaysOfWeek & dayFlag) == 0)
                                {
                                    continue;
                                }
                            }

                            AddDayWindow(
                                day,
                                hasRuleDailyWindow,
                                dailyStart,
                                dailyEnd,
                                rangeStart,
                                rangeEnd,
                                offset,
                                rawWindows);
                        }
                    }
                }

                return TrimToCompletedAt(MergeWindows(rawWindows), playout.CompletedAt);
            }

            default:
                return Array.Empty<PlayoutWindow>();
        }
    }

    private static IReadOnlyList<PlayoutWindow> TrimToCompletedAt(
        IReadOnlyList<PlayoutWindow> windows,
        DateTimeOffset? completedAt)
    {
        if (!completedAt.HasValue)
        {
            return windows;
        }

        var trimmed = new List<PlayoutWindow>();
        foreach (PlayoutWindow w in windows)
        {
            if (w.Start < completedAt.Value)
            {
                DateTimeOffset end = w.End < completedAt.Value ? w.End : completedAt.Value;
                if (w.Start < end)
                {
                    trimmed.Add(new PlayoutWindow(w.Start, end));
                }
            }
        }

        return MergeWindows(trimmed);
    }

    private static void GenerateDailyWindows(
        TimeSpan dailyStart,
        TimeSpan dailyEnd,
        DateTimeOffset rangeStart,
        DateTimeOffset rangeEnd,
        TimeSpan offset,
        List<PlayoutWindow> rawWindows)
    {
        DateTime startDay = new DateTime(rangeStart.Year, rangeStart.Month, rangeStart.Day).AddDays(-1);
        DateTime endDay = new DateTime(rangeEnd.Year, rangeEnd.Month, rangeEnd.Day).AddDays(1);

        for (DateTime day = startDay; day <= endDay; day = day.AddDays(1))
        {
            AddDayWindow(
                day,
                hasDailyWindow: true,
                dailyStart,
                dailyEnd,
                rangeStart,
                rangeEnd,
                offset,
                rawWindows);
        }
    }

    private static void AddDayWindow(
        DateTime day,
        bool hasDailyWindow,
        TimeSpan? dailyStart,
        TimeSpan? dailyEnd,
        DateTimeOffset rangeStart,
        DateTimeOffset rangeEnd,
        TimeSpan offset,
        List<PlayoutWindow> rawWindows)
    {
        DateTimeOffset winStart;
        DateTimeOffset winEnd;

        if (hasDailyWindow && dailyStart.HasValue && dailyEnd.HasValue)
        {
            TimeSpan start = dailyStart.Value;
            TimeSpan end = dailyEnd.Value;

            winStart = new DateTimeOffset(day.Year, day.Month, day.Day, start.Hours, start.Minutes, start.Seconds, offset);
            if (start < end)
            {
                winEnd = new DateTimeOffset(day.Year, day.Month, day.Day, end.Hours, end.Minutes, end.Seconds, offset);
            }
            else // Cruza a meia-noite (ex: 22:00 às 02:00)
            {
                DateTime next = day.AddDays(1);
                winEnd = new DateTimeOffset(next.Year, next.Month, next.Day, end.Hours, end.Minutes, end.Seconds, offset);
            }
        }
        else
        {
            winStart = new DateTimeOffset(day.Year, day.Month, day.Day, 0, 0, 0, offset);
            DateTime next = day.AddDays(1);
            winEnd = new DateTimeOffset(next.Year, next.Month, next.Day, 0, 0, 0, offset);
        }

        DateTimeOffset clippedStart = winStart < rangeStart ? rangeStart : winStart;
        DateTimeOffset clippedEnd = winEnd > rangeEnd ? rangeEnd : winEnd;

        if (clippedStart < clippedEnd)
        {
            rawWindows.Add(new PlayoutWindow(clippedStart, clippedEnd));
        }
    }

    private static bool DayMatchesRecurring(DateTime day, int startMonth, int startDay, int endMonth, int endDay)
    {
        bool wrapsYear = endMonth < startMonth || (endMonth == startMonth && endDay < startDay);
        if (!wrapsYear)
        {
            if (day.Month < startMonth || day.Month > endMonth)
            {
                return false;
            }

            if (day.Month == startMonth && day.Day < startDay)
            {
                return false;
            }

            if (day.Month == endMonth && day.Day > endDay)
            {
                return false;
            }

            return true;
        }

        // Faixa que cruza virada de ano (ex: 20/12 a 05/01)
        bool inLaterYear = (day.Month > startMonth) || (day.Month == startMonth && day.Day >= startDay);
        bool inEarlierYear = (day.Month < endMonth) || (day.Month == endMonth && day.Day <= endDay);
        return inLaterYear || inEarlierYear;
    }

    public static IReadOnlyList<PlayoutWindow> MergeWindows(IEnumerable<PlayoutWindow> rawWindows)
    {
        if (rawWindows is null)
        {
            return Array.Empty<PlayoutWindow>();
        }

        var list = rawWindows.Where(w => w.Start < w.End).ToList();
        if (list.Count == 0)
        {
            return Array.Empty<PlayoutWindow>();
        }

        var sorted = list.OrderBy(w => w.Start).ThenBy(w => w.End).ToList();
        var merged = new List<PlayoutWindow>();

        PlayoutWindow current = sorted[0];
        for (int i = 1; i < sorted.Count; i++)
        {
            PlayoutWindow next = sorted[i];
            if (next.Start <= current.End)
            {
                DateTimeOffset maxEnd = next.End > current.End ? next.End : current.End;
                current = new PlayoutWindow(current.Start, maxEnd);
            }
            else
            {
                merged.Add(current);
                current = next;
            }
        }

        merged.Add(current);
        return merged;
    }
}
