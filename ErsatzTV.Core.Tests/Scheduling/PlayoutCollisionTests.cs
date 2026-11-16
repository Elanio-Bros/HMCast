using System;
using System.Collections.Generic;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Scheduling;
using ErsatzTV.Core.Scheduling;
using LanguageExt;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Core.Tests.Scheduling;

[TestFixture]
public class PlayoutCollisionTests
{
    [Test]
    public void SempreAtivo_24h_With_Any_Other_Active_Playout_Should_Collide_Both_Ways_Including_PlayOnce_And_Different_Level()
    {
        var channel = new Channel(Guid.NewGuid()) { Id = 1, Name = "Test Channel" };

        var playout24_7 = new Playout
        {
            Id = 1,
            ChannelId = 1,
            Channel = channel,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.SempreAtivo,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            DailyStartTime = null,
            DailyEndTime = null
        };

        var playOncePlayout = new Playout
        {
            Id = 2,
            ChannelId = 1,
            Channel = channel,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.SempreAtivo,
            DeliveryMode = PlayoutDeliveryMode.PlayOnce,
            DailyStartTime = new TimeSpan(8, 0, 0),
            DailyEndTime = new TimeSpan(14, 0, 0)
        };

        var level2Playout = new Playout
        {
            Id = 3,
            ChannelId = 1,
            Channel = channel,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DiasDaSemana,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            DailyStartTime = new TimeSpan(8, 0, 0),
            DailyEndTime = new TimeSpan(14, 0, 0),
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new() { DaysOfWeek = CalendarDayOfWeek.Monday }
            }
        };

        var level4Playout = new Playout
        {
            Id = 4,
            ChannelId = 1,
            Channel = channel,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DatasEspecificas,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new()
                {
                    StartDate = new DateTimeOffset(2026, 12, 25, 0, 0, 0, TimeSpan.Zero),
                    EndDate = new DateTimeOffset(2026, 12, 25, 23, 59, 59, TimeSpan.Zero)
                }
            }
        };

        // 24/7 candidate vs others -> colide
        Option<PlayoutCollisionResult> c1 = PlayoutCollision.Find(playout24_7, new[] { playOncePlayout });
        c1.IsSome.ShouldBeTrue();

        Option<PlayoutCollisionResult> c2 = PlayoutCollision.Find(playout24_7, new[] { level2Playout });
        c2.IsSome.ShouldBeTrue();

        Option<PlayoutCollisionResult> c3 = PlayoutCollision.Find(playout24_7, new[] { level4Playout });
        c3.IsSome.ShouldBeTrue();

        // Outros candidates vs 24/7 other -> colide nos dois sentidos
        Option<PlayoutCollisionResult> r1 = PlayoutCollision.Find(playOncePlayout, new[] { playout24_7 });
        r1.IsSome.ShouldBeTrue();

        Option<PlayoutCollisionResult> r2 = PlayoutCollision.Find(level2Playout, new[] { playout24_7 });
        r2.IsSome.ShouldBeTrue();

        Option<PlayoutCollisionResult> r3 = PlayoutCollision.Find(level4Playout, new[] { playout24_7 });
        r3.IsSome.ShouldBeTrue();
    }

    [Test]
    public void SempreAtivo_24h_Disabled_Should_Not_Block()
    {
        var disabled24_7 = new Playout
        {
            Id = 1,
            ChannelId = 1,
            IsEnabled = false,
            CalendarMode = PlayoutCalendarMode.SempreAtivo,
            DailyStartTime = null,
            DailyEndTime = null
        };

        var activeCandidate = new Playout
        {
            Id = 2,
            ChannelId = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.SempreAtivo,
            DailyStartTime = new TimeSpan(8, 0, 0),
            DailyEndTime = new TimeSpan(14, 0, 0)
        };

        Option<PlayoutCollisionResult> result = PlayoutCollision.Find(activeCandidate, new[] { disabled24_7 });
        result.IsNone.ShouldBeTrue();

        // Candidato desativado também não causa colisão
        Option<PlayoutCollisionResult> resultCandDisabled = PlayoutCollision.Find(disabled24_7, new[] { activeCandidate });
        resultCandDisabled.IsNone.ShouldBeTrue();
    }

    [Test]
    public void SempreAtivo_With_08_To_14_And_14_To_22_Should_Not_Collide()
    {
        var p1 = new Playout
        {
            Id = 1,
            ChannelId = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.SempreAtivo,
            DailyStartTime = new TimeSpan(8, 0, 0),
            DailyEndTime = new TimeSpan(14, 0, 0)
        };

        var p2 = new Playout
        {
            Id = 2,
            ChannelId = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.SempreAtivo,
            DailyStartTime = new TimeSpan(14, 0, 0),
            DailyEndTime = new TimeSpan(22, 0, 0)
        };

        Option<PlayoutCollisionResult> result1 = PlayoutCollision.Find(p1, new[] { p2 });
        result1.IsNone.ShouldBeTrue();

        Option<PlayoutCollisionResult> result2 = PlayoutCollision.Find(p2, new[] { p1 });
        result2.IsNone.ShouldBeTrue();
    }

    [Test]
    public void Two_SempreAtivo_24h_Should_Collide()
    {
        var p1 = new Playout
        {
            Id = 1,
            ChannelId = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.SempreAtivo
        };

        var p2 = new Playout
        {
            Id = 2,
            ChannelId = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.SempreAtivo
        };

        Option<PlayoutCollisionResult> result = PlayoutCollision.Find(p2, new[] { p1 });
        result.IsSome.ShouldBeTrue();
    }

    [Test]
    public void Two_SempreAtivo_With_Overlapping_Windows_Should_Collide()
    {
        var p1 = new Playout
        {
            Id = 1,
            ChannelId = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.SempreAtivo,
            DailyStartTime = new TimeSpan(8, 0, 0),
            DailyEndTime = new TimeSpan(15, 0, 0)
        };

        var p2 = new Playout
        {
            Id = 2,
            ChannelId = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.SempreAtivo,
            DailyStartTime = new TimeSpan(14, 0, 0),
            DailyEndTime = new TimeSpan(22, 0, 0)
        };

        Option<PlayoutCollisionResult> result = PlayoutCollision.Find(p2, new[] { p1 });
        result.IsSome.ShouldBeTrue();
    }

    [Test]
    public void DiasDaSemana_MondayToFriday_Vs_SaturdaySunday_Should_Not_Collide()
    {
        var weekdays = new Playout
        {
            Id = 1,
            ChannelId = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DiasDaSemana,
            DailyStartTime = new TimeSpan(8, 0, 0),
            DailyEndTime = new TimeSpan(18, 0, 0),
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

        var weekends = new Playout
        {
            Id = 2,
            ChannelId = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DiasDaSemana,
            DailyStartTime = new TimeSpan(8, 0, 0),
            DailyEndTime = new TimeSpan(18, 0, 0),
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new()
                {
                    DaysOfWeek = CalendarDayOfWeek.Saturday | CalendarDayOfWeek.Sunday
                }
            }
        };

        Option<PlayoutCollisionResult> r1 = PlayoutCollision.Find(weekdays, new[] { weekends });
        r1.IsNone.ShouldBeTrue();

        Option<PlayoutCollisionResult> r2 = PlayoutCollision.Find(weekends, new[] { weekdays });
        r2.IsNone.ShouldBeTrue();
    }

    [Test]
    public void DiasDaSemana_Same_Days_And_Overlapping_Windows_Should_Collide()
    {
        var p1 = new Playout
        {
            Id = 1,
            ChannelId = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DiasDaSemana,
            DailyStartTime = new TimeSpan(8, 0, 0),
            DailyEndTime = new TimeSpan(15, 0, 0),
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new() { DaysOfWeek = CalendarDayOfWeek.Monday }
            }
        };

        var p2 = new Playout
        {
            Id = 2,
            ChannelId = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DiasDaSemana,
            DailyStartTime = new TimeSpan(14, 0, 0),
            DailyEndTime = new TimeSpan(20, 0, 0),
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new() { DaysOfWeek = CalendarDayOfWeek.Monday }
            }
        };

        Option<PlayoutCollisionResult> result = PlayoutCollision.Find(p2, new[] { p1 });
        result.IsSome.ShouldBeTrue();
    }

    [Test]
    public void DatasEspecificas_Two_Rules_On_Same_Date_With_Year_Should_Collide()
    {
        var p1 = new Playout
        {
            Id = 1,
            ChannelId = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DatasEspecificas,
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new()
                {
                    StartDate = new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero),
                    EndDate = new DateTimeOffset(2026, 12, 25, 23, 59, 59, TimeSpan.Zero)
                }
            }
        };

        var p2 = new Playout
        {
            Id = 2,
            ChannelId = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DatasEspecificas,
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new()
                {
                    StartDate = new DateTimeOffset(2026, 12, 25, 0, 0, 0, TimeSpan.Zero),
                    EndDate = new DateTimeOffset(2026, 12, 31, 23, 59, 59, TimeSpan.Zero)
                }
            }
        };

        Option<PlayoutCollisionResult> result = PlayoutCollision.Find(p2, new[] { p1 });
        result.IsSome.ShouldBeTrue();
    }

    [Test]
    public void DatasEspecificas_Two_Rules_On_Different_Years_Should_Not_Collide()
    {
        var p2026 = new Playout
        {
            Id = 1,
            ChannelId = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DatasEspecificas,
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new()
                {
                    StartDate = new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero),
                    EndDate = new DateTimeOffset(2026, 12, 25, 23, 59, 59, TimeSpan.Zero)
                }
            }
        };

        var p2027 = new Playout
        {
            Id = 2,
            ChannelId = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DatasEspecificas,
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new()
                {
                    StartDate = new DateTimeOffset(2027, 12, 24, 0, 0, 0, TimeSpan.Zero),
                    EndDate = new DateTimeOffset(2027, 12, 25, 23, 59, 59, TimeSpan.Zero)
                }
            }
        };

        Option<PlayoutCollisionResult> result = PlayoutCollision.Find(p2027, new[] { p2026 });
        result.IsNone.ShouldBeTrue();
    }

    [Test]
    public void DatasEspecificas_Two_Recurring_Rules_On_Same_Date_Without_Year_Should_Collide()
    {
        var p1 = new Playout
        {
            Id = 1,
            ChannelId = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DatasEspecificas,
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new()
                {
                    RecurringStartMonth = 12,
                    RecurringStartDay = 20,
                    RecurringEndMonth = 12,
                    RecurringEndDay = 25
                }
            }
        };

        var p2 = new Playout
        {
            Id = 2,
            ChannelId = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DatasEspecificas,
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new()
                {
                    RecurringStartMonth = 12,
                    RecurringStartDay = 25,
                    RecurringEndMonth = 12,
                    RecurringEndDay = 31
                }
            }
        };

        Option<PlayoutCollisionResult> result = PlayoutCollision.Find(p2, new[] { p1 });
        result.IsSome.ShouldBeTrue();
    }

    [Test]
    public void DatasEspecificas_Two_Recurring_Rules_On_Different_Dates_Should_Not_Collide()
    {
        var halloween = new Playout
        {
            Id = 1,
            ChannelId = 1,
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

        var christmas = new Playout
        {
            Id = 2,
            ChannelId = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DatasEspecificas,
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new()
                {
                    RecurringStartMonth = 12,
                    RecurringStartDay = 1,
                    RecurringEndMonth = 12,
                    RecurringEndDay = 31
                }
            }
        };

        Option<PlayoutCollisionResult> result = PlayoutCollision.Find(christmas, new[] { halloween });
        result.IsNone.ShouldBeTrue();
    }

    [Test]
    public void Different_Levels_Should_Never_Collide_Outside_24h()
    {
        // Nível 1 com janela diária (não é 24/7)
        var level1 = new Playout
        {
            Id = 1,
            ChannelId = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.SempreAtivo,
            DailyStartTime = new TimeSpan(8, 0, 0),
            DailyEndTime = new TimeSpan(14, 0, 0)
        };

        // Nível 2 (Dias da semana) com janela que sobrepõe o nível 1 (10:00 - 12:00)
        var level2 = new Playout
        {
            Id = 2,
            ChannelId = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DiasDaSemana,
            DailyStartTime = new TimeSpan(10, 0, 0),
            DailyEndTime = new TimeSpan(12, 0, 0),
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new() { DaysOfWeek = CalendarDayOfWeek.Monday }
            }
        };

        // Nível 3 (Datas recorrentes sem ano)
        var level3 = new Playout
        {
            Id = 3,
            ChannelId = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DatasEspecificas,
            DailyStartTime = new TimeSpan(10, 0, 0),
            DailyEndTime = new TimeSpan(12, 0, 0),
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new()
                {
                    RecurringStartMonth = 12,
                    RecurringStartDay = 25,
                    RecurringEndMonth = 12,
                    RecurringEndDay = 25
                }
            }
        };

        // Nível 4 (Datas com ano)
        var level4 = new Playout
        {
            Id = 4,
            ChannelId = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.DatasEspecificas,
            DailyStartTime = new TimeSpan(10, 0, 0),
            DailyEndTime = new TimeSpan(12, 0, 0),
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new()
                {
                    StartDate = new DateTimeOffset(2026, 12, 25, 0, 0, 0, TimeSpan.Zero),
                    EndDate = new DateTimeOffset(2026, 12, 25, 23, 59, 59, TimeSpan.Zero)
                }
            }
        };

        // Nível 2 vs Nível 1 -> não colide (nível maior vence)
        PlayoutCollision.Find(level2, new[] { level1 }).IsNone.ShouldBeTrue();
        PlayoutCollision.Find(level1, new[] { level2 }).IsNone.ShouldBeTrue();

        // Nível 4 vs Nível 2 -> não colide
        PlayoutCollision.Find(level4, new[] { level2 }).IsNone.ShouldBeTrue();
        PlayoutCollision.Find(level2, new[] { level4 }).IsNone.ShouldBeTrue();

        // Nível 4 vs Nível 3 -> não colide
        PlayoutCollision.Find(level4, new[] { level3 }).IsNone.ShouldBeTrue();
        PlayoutCollision.Find(level3, new[] { level4 }).IsNone.ShouldBeTrue();
    }

    [Test]
    public void PlayOnce_Plus_PlayOnce_Plus_Loop_Should_Be_Allowed()
    {
        var playOnce1 = new Playout
        {
            Id = 1,
            ChannelId = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.SempreAtivo,
            DeliveryMode = PlayoutDeliveryMode.PlayOnce,
            DailyStartTime = new TimeSpan(8, 0, 0),
            DailyEndTime = new TimeSpan(14, 0, 0)
        };

        var playOnce2 = new Playout
        {
            Id = 2,
            ChannelId = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.SempreAtivo,
            DeliveryMode = PlayoutDeliveryMode.PlayOnce,
            DailyStartTime = new TimeSpan(8, 0, 0),
            DailyEndTime = new TimeSpan(14, 0, 0)
        };

        var loop = new Playout
        {
            Id = 3,
            ChannelId = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.SempreAtivo,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            DailyStartTime = new TimeSpan(8, 0, 0),
            DailyEndTime = new TimeSpan(14, 0, 0)
        };

        // PlayOnce pode ser adicionado junto com outro PlayOnce e Loop
        PlayoutCollision.Find(playOnce1, new[] { playOnce2, loop }).IsNone.ShouldBeTrue();
        PlayoutCollision.Find(playOnce2, new[] { playOnce1, loop }).IsNone.ShouldBeTrue();
        PlayoutCollision.Find(loop, new[] { playOnce1, playOnce2 }).IsNone.ShouldBeTrue();
    }

    [Test]
    public void Loop_Plus_Loop_On_Same_Level_Overlapping_Should_Collide()
    {
        var loop1 = new Playout
        {
            Id = 1,
            ChannelId = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.SempreAtivo,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            DailyStartTime = new TimeSpan(8, 0, 0),
            DailyEndTime = new TimeSpan(14, 0, 0)
        };

        var loop2 = new Playout
        {
            Id = 2,
            ChannelId = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.SempreAtivo,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            DailyStartTime = new TimeSpan(10, 0, 0),
            DailyEndTime = new TimeSpan(16, 0, 0)
        };

        Option<PlayoutCollisionResult> result = PlayoutCollision.Find(loop2, new[] { loop1 });
        result.IsSome.ShouldBeTrue();
    }

    [Test]
    public void Loop_Plus_Schedule_On_Same_Level_Overlapping_Should_Collide()
    {
        var loop = new Playout
        {
            Id = 1,
            ChannelId = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.SempreAtivo,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            DailyStartTime = new TimeSpan(8, 0, 0),
            DailyEndTime = new TimeSpan(14, 0, 0)
        };

        var schedule = new Playout
        {
            Id = 2,
            ChannelId = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.SempreAtivo,
            SourceKind = ProgramScheduleSourceKind.Schedule,
            ProgramScheduleId = 10,
            DailyStartTime = new TimeSpan(8, 0, 0),
            DailyEndTime = new TimeSpan(14, 0, 0)
        };

        PlayoutCollision.Find(loop, new[] { schedule }).IsSome.ShouldBeTrue();
        PlayoutCollision.Find(schedule, new[] { loop }).IsSome.ShouldBeTrue();
    }

    [Test]
    public void Disabled_And_Completed_Playouts_Should_Be_Ignored()
    {
        var disabledPlayout = new Playout
        {
            Id = 1,
            ChannelId = 1,
            IsEnabled = false,
            CalendarMode = PlayoutCalendarMode.SempreAtivo,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            DailyStartTime = new TimeSpan(8, 0, 0),
            DailyEndTime = new TimeSpan(14, 0, 0)
        };

        var completedPlayout = new Playout
        {
            Id = 2,
            ChannelId = 1,
            IsEnabled = true,
            CompletedAt = DateTimeOffset.UtcNow,
            CalendarMode = PlayoutCalendarMode.SempreAtivo,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            DailyStartTime = new TimeSpan(8, 0, 0),
            DailyEndTime = new TimeSpan(14, 0, 0)
        };

        var candidate = new Playout
        {
            Id = 3,
            ChannelId = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.SempreAtivo,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            DailyStartTime = new TimeSpan(8, 0, 0),
            DailyEndTime = new TimeSpan(14, 0, 0)
        };

        Option<PlayoutCollisionResult> result = PlayoutCollision.Find(candidate, new[] { disabledPlayout, completedPlayout });
        result.IsNone.ShouldBeTrue();
    }

    [Test]
    public void Different_Channels_Should_Not_Collide()
    {
        var channel1 = new Playout
        {
            Id = 1,
            ChannelId = 1,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.SempreAtivo
        };

        var channel2 = new Playout
        {
            Id = 2,
            ChannelId = 2,
            IsEnabled = true,
            CalendarMode = PlayoutCalendarMode.SempreAtivo
        };

        Option<PlayoutCollisionResult> result = PlayoutCollision.Find(channel2, new[] { channel1 });
        result.IsNone.ShouldBeTrue();
    }
}
