using System;
using System.Collections.Generic;
using System.Linq;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Scheduling;
using ErsatzTV.Core.Interfaces.Scheduling;
using ErsatzTV.Core.Scheduling;
using Microsoft.Extensions.Localization;

namespace ErsatzTV.Formatters;

public static class PlayoutDisplayFormatter
{
    public static string FormatSourceKind(ProgramScheduleSourceKind sourceKind, IStringLocalizer loc = null) =>
        sourceKind switch
        {
            ProgramScheduleSourceKind.Schedule => loc?["Type_Schedule"] ?? "Grade",
            ProgramScheduleSourceKind.Playlist => loc?["Type_Playlist"] ?? "Playlist",
            ProgramScheduleSourceKind.Library => loc?["Type_Library"] ?? "Biblioteca",
            ProgramScheduleSourceKind.Folder => loc?["Type_Folder"] ?? "Pasta",
            ProgramScheduleSourceKind.Collection => loc?["Type_Collection"] ?? "Coleção",
            ProgramScheduleSourceKind.MediaItem => loc?["Type_Media"] ?? "Mídia",
            _ => sourceKind.ToString()
        };

    public static string FormatDeliveryAndPlayback(
        ProgramScheduleSourceKind sourceKind,
        PlayoutDeliveryMode deliveryMode,
        PlayoutPlaybackOrder playbackOrder,
        IStringLocalizer loc = null)
    {
        if (sourceKind == ProgramScheduleSourceKind.Schedule)
        {
            return loc?["Delivery_DefinedInSchedule"] ?? "Definido na Grade";
        }

        string delivery = deliveryMode == PlayoutDeliveryMode.Loop
            ? (loc?["Delivery_Loop"] ?? "Loop")
            : (loc?["Delivery_PlayOnce"] ?? "Tocar uma vez");

        if (sourceKind == ProgramScheduleSourceKind.MediaItem)
        {
            return delivery;
        }

        string playback = playbackOrder == PlayoutPlaybackOrder.Aleatorio
            ? (loc?["Playback_Random"] ?? "Aleatório")
            : (loc?["Playback_Sequential"] ?? "Sequencial");

        string template = loc?["Delivery_Playback_Combined"] ?? "{0} • {1}";
        return string.Format(System.Globalization.CultureInfo.CurrentCulture, template, delivery, playback);
    }

    public static string FormatExhibition(
        PlayoutCalendarMode calendarMode,
        IReadOnlyList<PlayoutCalendarRuleDto> rules,
        TimeSpan? dailyStartTime,
        TimeSpan? dailyEndTime,
        ProgramScheduleSourceKind sourceKind = ProgramScheduleSourceKind.Playlist,
        IStringLocalizer loc = null)
    {
        string timeWindow = null;
        if (sourceKind != ProgramScheduleSourceKind.Schedule)
        {
            if (dailyStartTime.HasValue && dailyEndTime.HasValue)
            {
                timeWindow = $"{dailyStartTime.Value:hh\\:mm} - {dailyEndTime.Value:hh\\:mm}";
            }
            else if (dailyStartTime.HasValue)
            {
                timeWindow = $"{dailyStartTime.Value:hh\\:mm}";
            }
        }

        switch (calendarMode)
        {
            case PlayoutCalendarMode.SempreAtivo:
            {
                string alwaysActive = loc?["Exhibition_AlwaysActive"] ?? "Sempre ativo";
                return string.IsNullOrEmpty(timeWindow) ? alwaysActive : $"{alwaysActive} • {timeWindow}";
            }

            case PlayoutCalendarMode.DiasDaSemana:
            {
                CalendarDayOfWeek days = rules != null && rules.Count > 0
                    ? rules[0].DaysOfWeek
                    : CalendarDayOfWeek.All;

                if (string.IsNullOrEmpty(timeWindow) && rules != null && rules.Count > 0 &&
                    rules[0].DailyStartTime.HasValue && rules[0].DailyEndTime.HasValue &&
                    sourceKind != ProgramScheduleSourceKind.Schedule)
                {
                    timeWindow = $"{rules[0].DailyStartTime.Value:hh\\:mm} - {rules[0].DailyEndTime.Value:hh\\:mm}";
                }

                string daysText;
                if (days == CalendarDayOfWeek.All)
                {
                    daysText = loc?["Exhibition_EveryDay"] ?? "Todos os dias";
                }
                else if (days == (CalendarDayOfWeek.Monday | CalendarDayOfWeek.Tuesday | CalendarDayOfWeek.Wednesday | CalendarDayOfWeek.Thursday | CalendarDayOfWeek.Friday))
                {
                    daysText = loc?["Exhibition_Weekdays"] ?? "Seg a Sex";
                }
                else if (days == (CalendarDayOfWeek.Saturday | CalendarDayOfWeek.Sunday))
                {
                    daysText = loc?["Exhibition_Weekends"] ?? "Sáb e Dom";
                }
                else
                {
                    var dayNames = new List<string>();
                    if (days.HasFlag(CalendarDayOfWeek.Monday)) dayNames.Add(loc?["Day_Monday"] ?? "Seg");
                    if (days.HasFlag(CalendarDayOfWeek.Tuesday)) dayNames.Add(loc?["Day_Tuesday"] ?? "Ter");
                    if (days.HasFlag(CalendarDayOfWeek.Wednesday)) dayNames.Add(loc?["Day_Wednesday"] ?? "Qua");
                    if (days.HasFlag(CalendarDayOfWeek.Thursday)) dayNames.Add(loc?["Day_Thursday"] ?? "Qui");
                    if (days.HasFlag(CalendarDayOfWeek.Friday)) dayNames.Add(loc?["Day_Friday"] ?? "Sex");
                    if (days.HasFlag(CalendarDayOfWeek.Saturday)) dayNames.Add(loc?["Day_Saturday"] ?? "Sáb");
                    if (days.HasFlag(CalendarDayOfWeek.Sunday)) dayNames.Add(loc?["Day_Sunday"] ?? "Dom");

                    daysText = dayNames.Count > 0 ? string.Join(", ", dayNames) : (loc?["Exhibition_NoRules"] ?? "Sem regras");
                }

                return string.IsNullOrEmpty(timeWindow) ? daysText : $"{daysText} • {timeWindow}";
            }

            case PlayoutCalendarMode.DatasEspecificas:
            {
                if (rules == null || rules.Count == 0)
                {
                    return loc?["Exhibition_NoRules"] ?? "Sem regras";
                }

                var formattedRules = new List<string>();
                string everyYearSuffix = loc?["Exhibition_EveryYear"] ?? "todo ano";

                foreach (PlayoutCalendarRuleDto rule in rules)
                {
                    string ruleText = string.Empty;
                    string ruleTimeWindow = null;

                    if (sourceKind != ProgramScheduleSourceKind.Schedule)
                    {
                        if (rule.DailyStartTime.HasValue && rule.DailyEndTime.HasValue)
                        {
                            ruleTimeWindow = $"{rule.DailyStartTime.Value:hh\\:mm} - {rule.DailyEndTime.Value:hh\\:mm}";
                        }
                        else if (!string.IsNullOrEmpty(timeWindow))
                        {
                            ruleTimeWindow = timeWindow;
                        }
                    }

                    if (rule.StartDate.HasValue && rule.EndDate.HasValue)
                    {
                        DateTimeOffset s = rule.StartDate.Value;
                        DateTimeOffset e = rule.EndDate.Value;

                        if (s.Date == e.Date)
                        {
                            ruleText = $"{s:dd/MM/yyyy}";
                        }
                        else if (s.Year == e.Year)
                        {
                            ruleText = $"{s:dd/MM} a {e:dd/MM}";
                        }
                        else
                        {
                            ruleText = $"{s:dd/MM/yyyy} a {e:dd/MM/yyyy}";
                        }
                    }
                    else if (rule.RecurringStartMonth.HasValue && rule.RecurringStartDay.HasValue)
                    {
                        int sm = rule.RecurringStartMonth.Value;
                        int sd = rule.RecurringStartDay.Value;
                        int em = rule.RecurringEndMonth ?? sm;
                        int ed = rule.RecurringEndDay ?? sd;

                        if (sm == em && sd == ed)
                        {
                            ruleText = $"{sd:D2}/{sm:D2} ({everyYearSuffix})";
                        }
                        else
                        {
                            ruleText = $"{sd:D2}/{sm:D2} a {ed:D2}/{em:D2} ({everyYearSuffix})";
                        }
                    }

                    if (!string.IsNullOrEmpty(ruleText))
                    {
                        if (!string.IsNullOrEmpty(ruleTimeWindow))
                        {
                            ruleText = $"{ruleText} • {ruleTimeWindow}";
                        }
                        formattedRules.Add(ruleText);
                    }
                }

                return formattedRules.Count > 0
                    ? string.Join(", ", formattedRules)
                    : (loc?["Exhibition_NoRules"] ?? "Sem regras");
            }

            default:
                return loc?["Exhibition_AlwaysActive"] ?? "Sempre ativo";
        }
    }

    public static string FormatExhibition(Playout playout, IStringLocalizer loc = null)
    {
        if (playout == null)
        {
            return string.Empty;
        }

        var rules = playout.CalendarRules?.OrderBy(r => r.Index).Select(r => new PlayoutCalendarRuleDto
        {
            Index = r.Index,
            DaysOfWeek = r.DaysOfWeek,
            StartDate = r.StartDate,
            EndDate = r.EndDate,
            RecurringStartMonth = r.RecurringStartMonth,
            RecurringStartDay = r.RecurringStartDay,
            RecurringEndMonth = r.RecurringEndMonth,
            RecurringEndDay = r.RecurringEndDay,
            DailyStartTime = r.DailyStartTime,
            DailyEndTime = r.DailyEndTime
        }).ToList() ?? new List<PlayoutCalendarRuleDto>();

        return FormatExhibition(
            playout.CalendarMode,
            rules,
            playout.DailyStartTime,
            playout.DailyEndTime,
            playout.SourceKind,
            loc);
    }

    public static string FormatExhibition(PlayoutNameViewModel viewModel, IStringLocalizer loc = null)
    {
        if (viewModel == null)
        {
            return string.Empty;
        }

        return FormatExhibition(
            viewModel.CalendarMode,
            viewModel.CalendarRules ?? new List<PlayoutCalendarRuleDto>(),
            viewModel.DailyStartTime,
            viewModel.DailyEndTime,
            viewModel.SourceKind,
            loc);
    }

    public static PlayoutRuntimeStatus CalculateStatus(
        Playout playout,
        DateTimeOffset currentTime,
        IPlayoutCalendarEvaluator evaluator = null)
    {
        if (playout == null || !playout.IsEnabled)
        {
            return PlayoutRuntimeStatus.Disabled;
        }

        if (playout.CompletedAt.HasValue)
        {
            return PlayoutRuntimeStatus.Completed;
        }

        evaluator ??= new PlayoutCalendarEvaluator();
        return evaluator.GetPlayoutStatus(playout, currentTime);
    }

    public static PlayoutRuntimeStatus CalculateStatus(
        PlayoutNameViewModel viewModel,
        DateTimeOffset currentTime,
        IPlayoutCalendarEvaluator evaluator = null)
    {
        if (viewModel == null || !viewModel.IsEnabled)
        {
            return PlayoutRuntimeStatus.Disabled;
        }

        if (viewModel.CompletedAt.HasValue)
        {
            return PlayoutRuntimeStatus.Completed;
        }

        var playout = new Playout
        {
            Id = viewModel.PlayoutId,
            IsEnabled = viewModel.IsEnabled,
            CompletedAt = viewModel.CompletedAt,
            CalendarMode = viewModel.CalendarMode,
            SourceKind = viewModel.SourceKind,
            DailyStartTime = viewModel.DailyStartTime,
            DailyEndTime = viewModel.DailyEndTime,
            CalendarRules = viewModel.CalendarRules?.Select(r => new PlayoutCalendarRule
            {
                Index = r.Index,
                DaysOfWeek = r.DaysOfWeek,
                StartDate = r.StartDate,
                EndDate = r.EndDate,
                RecurringStartMonth = r.RecurringStartMonth,
                RecurringStartDay = r.RecurringStartDay,
                RecurringEndMonth = r.RecurringEndMonth,
                RecurringEndDay = r.RecurringEndDay,
                DailyStartTime = r.DailyStartTime,
                DailyEndTime = r.DailyEndTime
            }).ToList() ?? new List<PlayoutCalendarRule>()
        };

        evaluator ??= new PlayoutCalendarEvaluator();
        return evaluator.GetPlayoutStatus(playout, currentTime);
    }
}
