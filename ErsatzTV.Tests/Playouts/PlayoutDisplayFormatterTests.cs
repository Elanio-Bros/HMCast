using System;
using System.Collections.Generic;
using System.IO;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Scheduling;
using ErsatzTV.Formatters;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Tests.Playouts;

[TestFixture]
public class PlayoutDisplayFormatterTests
{
    [Test]
    public void FormatDeliveryAndPlayback_Schedule_Should_Return_DefinedInSchedule()
    {
        string result = PlayoutDisplayFormatter.FormatDeliveryAndPlayback(
            ProgramScheduleSourceKind.Schedule,
            PlayoutDeliveryMode.Loop,
            PlayoutPlaybackOrder.Sequencial);

        result.ShouldBe("Definido na Grade");
    }

    [Test]
    public void FormatDeliveryAndPlayback_Media_Should_Return_OnlyDelivery()
    {
        PlayoutDisplayFormatter.FormatDeliveryAndPlayback(
            ProgramScheduleSourceKind.MediaItem,
            PlayoutDeliveryMode.Loop,
            PlayoutPlaybackOrder.Sequencial).ShouldBe("Loop");

        PlayoutDisplayFormatter.FormatDeliveryAndPlayback(
            ProgramScheduleSourceKind.MediaItem,
            PlayoutDeliveryMode.PlayOnce,
            PlayoutPlaybackOrder.Aleatorio).ShouldBe("Tocar uma vez");
    }

    [Test]
    public void FormatDeliveryAndPlayback_Playlist_Should_Return_CombinedDeliveryAndPlayback()
    {
        PlayoutDisplayFormatter.FormatDeliveryAndPlayback(
            ProgramScheduleSourceKind.Playlist,
            PlayoutDeliveryMode.Loop,
            PlayoutPlaybackOrder.Sequencial).ShouldBe("Loop • Sequencial");

        PlayoutDisplayFormatter.FormatDeliveryAndPlayback(
            ProgramScheduleSourceKind.Playlist,
            PlayoutDeliveryMode.PlayOnce,
            PlayoutPlaybackOrder.Aleatorio).ShouldBe("Tocar uma vez • Aleatório");

        PlayoutDisplayFormatter.FormatDeliveryAndPlayback(
            ProgramScheduleSourceKind.Library,
            PlayoutDeliveryMode.Loop,
            PlayoutPlaybackOrder.Aleatorio).ShouldBe("Loop • Aleatório");

        PlayoutDisplayFormatter.FormatDeliveryAndPlayback(
            ProgramScheduleSourceKind.Folder,
            PlayoutDeliveryMode.PlayOnce,
            PlayoutPlaybackOrder.Sequencial).ShouldBe("Tocar uma vez • Sequencial");
    }

    [Test]
    public void FormatSourceKind_Should_Return_LegibleBadges()
    {
        PlayoutDisplayFormatter.FormatSourceKind(ProgramScheduleSourceKind.Schedule).ShouldBe("Grade");
        PlayoutDisplayFormatter.FormatSourceKind(ProgramScheduleSourceKind.Playlist).ShouldBe("Playlist");
        PlayoutDisplayFormatter.FormatSourceKind(ProgramScheduleSourceKind.Library).ShouldBe("Biblioteca");
        PlayoutDisplayFormatter.FormatSourceKind(ProgramScheduleSourceKind.Folder).ShouldBe("Pasta");
        PlayoutDisplayFormatter.FormatSourceKind(ProgramScheduleSourceKind.Collection).ShouldBe("Coleção");
        PlayoutDisplayFormatter.FormatSourceKind(ProgramScheduleSourceKind.MediaItem).ShouldBe("Mídia");
    }

    [Test]
    public void FormatExhibition_SempreAtivo_WithoutDailyWindow_Should_Return_SempreAtivo()
    {
        string result = PlayoutDisplayFormatter.FormatExhibition(
            PlayoutCalendarMode.SempreAtivo,
            [],
            null,
            null);

        result.ShouldBe("Sempre ativo");
    }

    [Test]
    public void FormatExhibition_SempreAtivo_WithDailyWindow_Should_Return_SempreAtivo_WithTimeWindow()
    {
        string result = PlayoutDisplayFormatter.FormatExhibition(
            PlayoutCalendarMode.SempreAtivo,
            [],
            new TimeSpan(8, 0, 0),
            new TimeSpan(18, 0, 0));

        result.ShouldBe("Sempre ativo • 08:00 - 18:00");
    }

    [Test]
    public void FormatExhibition_Schedule_Should_Ignore_DailyWindow()
    {
        string result = PlayoutDisplayFormatter.FormatExhibition(
            PlayoutCalendarMode.SempreAtivo,
            [],
            new TimeSpan(8, 0, 0),
            new TimeSpan(18, 0, 0),
            sourceKind: ProgramScheduleSourceKind.Schedule);

        result.ShouldBe("Sempre ativo");
    }

    [Test]
    public void FormatExhibition_DiasDaSemana_Weekdays_WithWindow_Should_Return_SegASex_WithTime()
    {
        var rules = new List<PlayoutCalendarRuleDto>
        {
            new()
            {
                DaysOfWeek = CalendarDayOfWeek.Monday | CalendarDayOfWeek.Tuesday |
                             CalendarDayOfWeek.Wednesday | CalendarDayOfWeek.Thursday |
                             CalendarDayOfWeek.Friday
            }
        };

        string result = PlayoutDisplayFormatter.FormatExhibition(
            PlayoutCalendarMode.DiasDaSemana,
            rules,
            new TimeSpan(8, 0, 0),
            new TimeSpan(18, 0, 0));

        result.ShouldBe("Seg a Sex • 08:00 - 18:00");
    }

    [Test]
    public void FormatExhibition_DiasDaSemana_Weekends_Should_Return_SabEDom()
    {
        var rules = new List<PlayoutCalendarRuleDto>
        {
            new()
            {
                DaysOfWeek = CalendarDayOfWeek.Saturday | CalendarDayOfWeek.Sunday
            }
        };

        string result = PlayoutDisplayFormatter.FormatExhibition(
            PlayoutCalendarMode.DiasDaSemana,
            rules,
            null,
            null);

        result.ShouldBe("Sáb e Dom");
    }

    [Test]
    public void FormatExhibition_DiasDaSemana_CustomDays_Should_Return_CommaSeparatedList()
    {
        var rules = new List<PlayoutCalendarRuleDto>
        {
            new()
            {
                DaysOfWeek = CalendarDayOfWeek.Monday | CalendarDayOfWeek.Wednesday | CalendarDayOfWeek.Friday
            }
        };

        string result = PlayoutDisplayFormatter.FormatExhibition(
            PlayoutCalendarMode.DiasDaSemana,
            rules,
            null,
            null);

        result.ShouldBe("Seg, Qua, Sex");
    }

    [Test]
    public void FormatExhibition_DatasEspecificas_DateRangeInSameYear_Should_Return_DateRange()
    {
        var rules = new List<PlayoutCalendarRuleDto>
        {
            new()
            {
                StartDate = new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero),
                EndDate = new DateTimeOffset(2026, 12, 25, 23, 59, 59, TimeSpan.Zero)
            }
        };

        string result = PlayoutDisplayFormatter.FormatExhibition(
            PlayoutCalendarMode.DatasEspecificas,
            rules,
            null,
            null);

        result.ShouldBe("20/12 a 25/12");
    }

    [Test]
    public void FormatExhibition_DatasEspecificas_RecurringWithoutYear_SingleDay_Should_Return_TodoAno()
    {
        var rules = new List<PlayoutCalendarRuleDto>
        {
            new()
            {
                RecurringStartMonth = 12,
                RecurringStartDay = 25,
                RecurringEndMonth = 12,
                RecurringEndDay = 25
            }
        };

        string result = PlayoutDisplayFormatter.FormatExhibition(
            PlayoutCalendarMode.DatasEspecificas,
            rules,
            null,
            null);

        result.ShouldBe("25/12 (todo ano)");
    }

    [Test]
    public void FormatExhibition_DatasEspecificas_RecurringWithoutYear_RangeWithDailyWindow()
    {
        var rules = new List<PlayoutCalendarRuleDto>
        {
            new()
            {
                RecurringStartMonth = 12,
                RecurringStartDay = 20,
                RecurringEndMonth = 12,
                RecurringEndDay = 25,
                DailyStartTime = new TimeSpan(8, 0, 0),
                DailyEndTime = new TimeSpan(18, 0, 0)
            }
        };

        string result = PlayoutDisplayFormatter.FormatExhibition(
            PlayoutCalendarMode.DatasEspecificas,
            rules,
            null,
            null);

        result.ShouldBe("20/12 a 25/12 (todo ano) • 08:00 - 18:00");
    }

    [Test]
    public void CalculateStatus_Should_Cover_All_Five_Statuses()
    {
        var now = new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);

        // 1. Disabled
        var disabledPlayout = new PlayoutNameViewModel(
            1, PlayoutScheduleKind.Classic, "Channel 1", "1", ChannelPlayoutMode.Continuous,
            "Schedule", "", null, new PlayoutBuildStatus(), IsEnabled: false);
        PlayoutDisplayFormatter.CalculateStatus(disabledPlayout, now).ShouldBe(PlayoutRuntimeStatus.Disabled);

        // 2. Completed
        var completedPlayout = new PlayoutNameViewModel(
            2, PlayoutScheduleKind.Classic, "Channel 1", "1", ChannelPlayoutMode.Continuous,
            "Schedule", "", null, new PlayoutBuildStatus(), IsEnabled: true,
            CompletedAt: now.AddHours(-1));
        PlayoutDisplayFormatter.CalculateStatus(completedPlayout, now).ShouldBe(PlayoutRuntimeStatus.Completed);

        // 3. ActiveInTransmission (SempreAtivo)
        var activePlayout = new PlayoutNameViewModel(
            3, PlayoutScheduleKind.Classic, "Channel 1", "1", ChannelPlayoutMode.Continuous,
            "Schedule", "", null, new PlayoutBuildStatus(), IsEnabled: true,
            CalendarMode: PlayoutCalendarMode.SempreAtivo);
        PlayoutDisplayFormatter.CalculateStatus(activePlayout, now).ShouldBe(PlayoutRuntimeStatus.ActiveInTransmission);

        // 4. ScheduledFuture (regra futura)
        var futureRule = new PlayoutCalendarRuleDto
        {
            StartDate = now.AddDays(5),
            EndDate = now.AddDays(10)
        };
        var futurePlayout = new PlayoutNameViewModel(
            4, PlayoutScheduleKind.Classic, "Channel 1", "1", ChannelPlayoutMode.Continuous,
            "Schedule", "", null, new PlayoutBuildStatus(), IsEnabled: true,
            CalendarMode: PlayoutCalendarMode.DatasEspecificas,
            CalendarRules: [futureRule]);
        PlayoutDisplayFormatter.CalculateStatus(futurePlayout, now).ShouldBe(PlayoutRuntimeStatus.ScheduledFuture);

        // 5. OutOfPeriod (regra expirada)
        var pastRule = new PlayoutCalendarRuleDto
        {
            StartDate = now.AddDays(-10),
            EndDate = now.AddDays(-5)
        };
        var pastPlayout = new PlayoutNameViewModel(
            5, PlayoutScheduleKind.Classic, "Channel 1", "1", ChannelPlayoutMode.Continuous,
            "Schedule", "", null, new PlayoutBuildStatus(), IsEnabled: true,
            CalendarMode: PlayoutCalendarMode.DatasEspecificas,
            CalendarRules: [pastRule]);
        PlayoutDisplayFormatter.CalculateStatus(pastPlayout, now).ShouldBe(PlayoutRuntimeStatus.OutOfPeriod);
    }

    [Test]
    public void PlayoutsRazor_Dispose_Should_Cancel_And_Dispose_PeriodicTimer()
    {
        // Valida estaticamente no código do componente Playouts.razor o cancelamento e descarte do timer
        string[] candidates =
        [
            Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", "ErsatzTV", "Pages", "Playouts.razor"),
            Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "ErsatzTV", "Pages", "Playouts.razor"),
            @"D:\Projetos\Video_TV\HMCast\ErsatzTV\Pages\Playouts.razor"
        ];

        string? razorPath = null;
        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                razorPath = candidate;
                break;
            }
        }

        razorPath.ShouldNotBeNull("Playouts.razor não foi encontrado nos caminhos de teste.");
        string razorCode = File.ReadAllText(razorPath);

        // Busca confirma o cancelamento do timer no Dispose
        razorCode.ShouldContain("public void Dispose()");
        razorCode.ShouldContain("_timerCts.Cancel()");
        razorCode.ShouldContain("_timerCts.Dispose()");
        razorCode.ShouldContain("_refreshTimer?.Dispose()");
    }
}
