using System;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Streaming;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Core.Tests.Streaming;

[TestFixture]
public class ScreenLayoutEngineTests
{
    private ILogger<ScreenLayoutEngine> _logger;
    private ScreenLayoutEngine _engine;

    [SetUp]
    public void SetUp()
    {
        _logger = Substitute.For<ILogger<ScreenLayoutEngine>>();
        _engine = new ScreenLayoutEngine(_logger);
    }

    [Test]
    public void ResolveActiveLayout_Should_Prioritize_ScheduleItem_Over_Playout_And_Channel()
    {
        var channelLayout = new ScreenLayout { Id = 1, Name = "Channel Layout" };
        var playoutLayout = new ScreenLayout { Id = 2, Name = "Playout Layout" };
        var scheduleItemLayout = new ScreenLayout { Id = 3, Name = "ScheduleItem Layout" };

        var channel = new Channel(Guid.NewGuid()) { ScreenLayout = channelLayout };
        var playout = new Playout { ScreenLayout = playoutLayout };
        var scheduleItem = new ProgramScheduleItem { ScreenLayout = scheduleItemLayout };

        var resolved = _engine.ResolveActiveLayout(scheduleItem, playout, channel);

        resolved.IsSome.ShouldBeTrue();
        foreach (ScreenLayout sl in resolved)
        {
            sl.Id.ShouldBe(3);
            sl.Name.ShouldBe("ScheduleItem Layout");
        }
    }

    [Test]
    public void ResolveActiveLayout_Should_Prioritize_Playout_Over_Channel()
    {
        var channelLayout = new ScreenLayout { Id = 1, Name = "Channel Layout" };
        var playoutLayout = new ScreenLayout { Id = 2, Name = "Playout Layout" };

        var channel = new Channel(Guid.NewGuid()) { ScreenLayout = channelLayout };
        var playout = new Playout { ScreenLayout = playoutLayout };

        var resolved = _engine.ResolveActiveLayout(playout, channel);

        resolved.IsSome.ShouldBeTrue();
        foreach (ScreenLayout sl in resolved)
        {
            sl.Id.ShouldBe(2);
            sl.Name.ShouldBe("Playout Layout");
        }
    }

    [Test]
    public void ResolveActiveLayout_Should_Fallback_To_Channel_When_Playout_Has_No_Layout()
    {
        var channelLayout = new ScreenLayout { Id = 1, Name = "Channel Layout" };

        var channel = new Channel(Guid.NewGuid()) { ScreenLayout = channelLayout };
        var playout = new Playout { ScreenLayout = null };

        var resolved = _engine.ResolveActiveLayout(playout, channel);

        resolved.IsSome.ShouldBeTrue();
        foreach (ScreenLayout sl in resolved)
        {
            sl.Id.ShouldBe(1);
        }
    }

    [Test]
    public void ResolveActiveLayout_Should_Return_None_When_No_Layout_Configured()
    {
        var channel = new Channel(Guid.NewGuid()) { ScreenLayout = null };
        var playout = new Playout { ScreenLayout = null };
        var scheduleItem = new ProgramScheduleItem { ScreenLayout = null };

        var resolved = _engine.ResolveActiveLayout(scheduleItem, playout, channel);

        resolved.IsNone.ShouldBeTrue();
    }
}
