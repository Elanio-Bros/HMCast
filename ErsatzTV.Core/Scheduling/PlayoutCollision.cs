using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Scheduling;
using LanguageExt;

namespace ErsatzTV.Core.Scheduling;

public record PlayoutCollisionResult(Playout ConflictingPlayout, string Reason);

public static class PlayoutCollision
{
    public static Option<PlayoutCollisionResult> Find(Playout candidate, IEnumerable<Playout> others)
    {
        if (candidate is null || !candidate.IsEnabled || candidate.CompletedAt.HasValue || others is null)
        {
            return Option<PlayoutCollisionResult>.None;
        }

        bool candidateIs24_7 = IsAlwaysActive24Hours(candidate);
        int candidateLevel = GetPrecedenceLevel(candidate);
        bool candidateIsPlayOnce = IsPlayOnce(candidate);

        foreach (Playout other in others)
        {
            if (other is null || !other.IsEnabled || other.CompletedAt.HasValue)
            {
                continue;
            }

            // Ignorar o próprio playout
            if (candidate.Id != 0 && other.Id == candidate.Id)
            {
                continue;
            }

            // Ignorar canal diferente quando ambos tiverem canal definido
            if (candidate.ChannelId != 0 && other.ChannelId != 0 && candidate.ChannelId != other.ChannelId)
            {
                continue;
            }

            bool otherIs24_7 = IsAlwaysActive24Hours(other);

            // Regra 24/7 (bloqueia o canal inteiro nos dois sentidos)
            if (candidateIs24_7)
            {
                return new PlayoutCollisionResult(
                    other,
                    $"Playout 24/7 ocupa o canal inteiro e colide com o playout '{GetPlayoutName(other)}'.");
            }

            if (otherIs24_7)
            {
                return new PlayoutCollisionResult(
                    other,
                    $"O playout '{GetPlayoutName(other)}' é 24/7 e bloqueia o canal inteiro.");
            }

            // Fora do caso 24/7: níveis diferentes nunca colidem
            int otherLevel = GetPrecedenceLevel(other);
            if (candidateLevel != otherLevel)
            {
                continue;
            }

            // No mesmo nível: regra da fila PlayOnce
            // Pode haver múltiplos PlayOnce e no máximo UM Loop/Schedule.
            // Dois PlayOnce não colidem. PlayOnce + Loop/Schedule não colidem.
            bool otherIsPlayOnce = IsPlayOnce(other);
            if (candidateIsPlayOnce || otherIsPlayOnce)
            {
                continue;
            }

            // Dois Loop/Schedule no mesmo nível colidem se houver sobreposição temporal
            if (DoWindowsOverlap(candidate, other, candidateLevel))
            {
                return new PlayoutCollisionResult(
                    other,
                    $"Sobreposição de horários no nível {candidateLevel} com o playout '{GetPlayoutName(other)}'.");
            }
        }

        return Option<PlayoutCollisionResult>.None;
    }

    public static bool IsAlwaysActive24Hours(Playout playout)
    {
        if (playout is null || playout.CalendarMode != PlayoutCalendarMode.SempreAtivo)
        {
            return false;
        }

        bool isSchedule = playout.ProgramScheduleId.HasValue ||
                          playout.ProgramSchedule != null ||
                          (playout.SourceKind == ProgramScheduleSourceKind.Schedule && playout.SourceId.HasValue);

        if (isSchedule)
        {
            return true;
        }

        TimeSpan? start = playout.DailyStartTime;
        TimeSpan? end = playout.DailyEndTime;

        return !start.HasValue || !end.HasValue || start == end;
    }

    public static int GetPrecedenceLevel(Playout playout)
    {
        if (playout is null)
        {
            return 0;
        }

        if (playout.CalendarMode == PlayoutCalendarMode.DatasEspecificas)
        {
            if (playout.CalendarRules != null && playout.CalendarRules.Any(r => r.StartDate.HasValue || r.EndDate.HasValue))
            {
                return 4;
            }

            if (playout.CalendarRules != null && playout.CalendarRules.Any(r => r.RecurringStartMonth.HasValue && r.RecurringStartDay.HasValue))
            {
                return 3;
            }

            return 4;
        }

        if (playout.CalendarMode == PlayoutCalendarMode.DiasDaSemana)
        {
            return 2;
        }

        return 1;
    }

    public static bool IsPlayOnce(Playout playout)
    {
        if (playout is null)
        {
            return false;
        }

        bool isSchedule = playout.ProgramScheduleId.HasValue ||
                          playout.ProgramSchedule != null ||
                          (playout.SourceKind == ProgramScheduleSourceKind.Schedule && playout.SourceId.HasValue);

        if (isSchedule)
        {
            return false;
        }

        return playout.DeliveryMode == PlayoutDeliveryMode.PlayOnce;
    }

    public static string GetPlayoutName(Playout playout)
    {
        if (playout is null)
        {
            return "Playout desconhecido";
        }

        if (playout.ProgramSchedule != null && !string.IsNullOrWhiteSpace(playout.ProgramSchedule.Name))
        {
            return playout.ProgramSchedule.Name;
        }

        if (!string.IsNullOrWhiteSpace(playout.ScheduleFile))
        {
            return Path.GetFileName(playout.ScheduleFile);
        }

        if (!string.IsNullOrWhiteSpace(playout.Folder))
        {
            return playout.Folder;
        }

        if (playout.SourceKind != ProgramScheduleSourceKind.Schedule)
        {
            return $"{playout.SourceKind} #{playout.SourceId ?? playout.Id}";
        }

        return $"Playout #{playout.Id}";
    }

    private static bool DoWindowsOverlap(Playout candidate, Playout other, int level)
    {
        DateTimeOffset rangeStart;
        DateTimeOffset rangeEnd;

        switch (level)
        {
            case 1: // SempreAtivo com janela diária
            {
                rangeStart = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
                rangeEnd = rangeStart.AddDays(2);
                break;
            }

            case 2: // DiasDaSemana
            {
                // 2026-01-04 foi um domingo
                rangeStart = new DateTimeOffset(2026, 1, 4, 0, 0, 0, TimeSpan.Zero);
                rangeEnd = rangeStart.AddDays(8);
                break;
            }

            case 3: // Datas sem ano (recorrente)
            {
                rangeStart = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
                rangeEnd = new DateTimeOffset(2032, 1, 2, 0, 0, 0, TimeSpan.Zero);
                break;
            }

            case 4: // Datas com ano
            {
                var dates = new List<DateTimeOffset>();
                if (candidate.CalendarRules != null)
                {
                    dates.AddRange(candidate.CalendarRules.Where(r => r.StartDate.HasValue).Select(r => r.StartDate!.Value));
                    dates.AddRange(candidate.CalendarRules.Where(r => r.EndDate.HasValue).Select(r => r.EndDate!.Value));
                }
                if (other.CalendarRules != null)
                {
                    dates.AddRange(other.CalendarRules.Where(r => r.StartDate.HasValue).Select(r => r.StartDate!.Value));
                    dates.AddRange(other.CalendarRules.Where(r => r.EndDate.HasValue).Select(r => r.EndDate!.Value));
                }

                if (dates.Count == 0)
                {
                    return false;
                }

                DateTimeOffset minDate = dates.Min();
                DateTimeOffset maxDate = dates.Max();

                rangeStart = new DateTimeOffset(minDate.Year, minDate.Month, minDate.Day, 0, 0, 0, minDate.Offset).AddDays(-1);
                rangeEnd = new DateTimeOffset(maxDate.Year, maxDate.Month, maxDate.Day, 0, 0, 0, maxDate.Offset).AddDays(2);
                break;
            }

            default:
                return false;
        }

        IReadOnlyList<PlayoutWindow> candWindows = PlayoutWindows.For(candidate, rangeStart, rangeEnd);
        IReadOnlyList<PlayoutWindow> otherWindows = PlayoutWindows.For(other, rangeStart, rangeEnd);

        if (candWindows.Count == 0 || otherWindows.Count == 0)
        {
            return false;
        }

        int i = 0, j = 0;
        while (i < candWindows.Count && j < otherWindows.Count)
        {
            PlayoutWindow w1 = candWindows[i];
            PlayoutWindow w2 = otherWindows[j];

            if (w1.Start < w2.End && w2.Start < w1.End)
            {
                return true;
            }

            if (w1.End <= w2.Start)
            {
                i++;
            }
            else
            {
                j++;
            }
        }

        return false;
    }
}
