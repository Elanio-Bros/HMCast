using System;
using System.Collections.Generic;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Filler;
using ErsatzTV.Core.Interfaces.Streaming;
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

    [Test]
    public void GenerateFilterSteps_Should_Return_Empty_When_Layout_Has_No_Elements()
    {
        var layout = new ScreenLayout { Elements = new List<ScreenLayoutElement>() };
        var playoutItem = new PlayoutItem { Start = DateTime.UtcNow, Finish = DateTime.UtcNow.AddMinutes(30) };

        ScreenLayoutFilterResult result = _engine.GenerateFilterSteps(
            layout,
            playoutItem,
            DateTimeOffset.UtcNow,
            1920,
            1080);

        result.FilterComplexSteps.ShouldBeEmpty();
        result.AdditionalInputs.ShouldBeEmpty();
    }

    [Test]
    public void GenerateFilterSteps_Should_Return_Empty_When_Layout_Is_Null()
    {
        var playoutItem = new PlayoutItem { Start = DateTime.UtcNow, Finish = DateTime.UtcNow.AddMinutes(30) };

        ScreenLayoutFilterResult result = _engine.GenerateFilterSteps(
            null,
            playoutItem,
            DateTimeOffset.UtcNow,
            1920,
            1080);

        result.FilterComplexSteps.ShouldBeEmpty();
        result.AdditionalInputs.ShouldBeEmpty();
    }

    [Test]
    public void GenerateFilterSteps_Should_Generate_Overlay_For_Image()
    {
        var layout = new ScreenLayout
        {
            Elements = new List<ScreenLayoutElement>
            {
                new()
                {
                    Id = 1,
                    Name = "Logo Top Right",
                    ElementType = ScreenLayoutElementType.Image,
                    ContentPath = "/media/logos/channel_logo.png",
                    X = 0.9,
                    Y = 0.05,
                    Opacity = 0.85
                }
            }
        };

        var now = DateTimeOffset.UtcNow;
        var playoutItem = new PlayoutItem
        {
            Start = now.AddMinutes(-5).UtcDateTime,
            Finish = now.AddMinutes(25).UtcDateTime
        };

        ScreenLayoutFilterResult result = _engine.GenerateFilterSteps(
            layout,
            playoutItem,
            now,
            1920,
            1080);

        result.AdditionalInputs.ShouldContain("/media/logos/channel_logo.png");
        result.FilterComplexSteps.Count.ShouldBe(1);

        // 0.9 * 1920 = 1728; 0.05 * 1080 = 54
        result.FilterComplexSteps[0].ShouldContain("overlay=x=1728:y=54");
    }

    [Test]
    public void GenerateFilterSteps_Should_Generate_Overlay_With_Loop_For_Video()
    {
        var layout = new ScreenLayout
        {
            Elements = new List<ScreenLayoutElement>
            {
                new()
                {
                    Id = 2,
                    Name = "Animated Lower Third Bug",
                    ElementType = ScreenLayoutElementType.Video,
                    ContentPath = "/media/animations/lower_third.webm",
                    X = 0.05,
                    Y = 0.85,
                    Opacity = 1.0
                }
            }
        };

        var now = DateTimeOffset.UtcNow;
        var playoutItem = new PlayoutItem
        {
            Start = now.AddMinutes(-5).UtcDateTime,
            Finish = now.AddMinutes(25).UtcDateTime
        };

        ScreenLayoutFilterResult result = _engine.GenerateFilterSteps(
            layout,
            playoutItem,
            now,
            1920,
            1080);

        result.AdditionalInputs.ShouldContain("/media/animations/lower_third.webm");
        result.AdditionalInputOptions.ShouldNotBeNull();
        result.AdditionalInputOptions.ShouldContain("-stream_loop -1");
        result.FilterComplexSteps.Count.ShouldBe(1);

        // 0.05 * 1920 = 96; 0.85 * 1080 = 918
        result.FilterComplexSteps[0].ShouldContain("overlay=x=96:y=918");
        result.FilterComplexSteps[0].ShouldContain("eof_action=repeat");
        result.FilterComplexSteps[0].ShouldContain("shortest=0");
    }

    [Test]
    public void GenerateFilterSteps_Should_Generate_DrawText_For_Text()
    {
        var layout = new ScreenLayout
        {
            Elements = new List<ScreenLayoutElement>
            {
                new()
                {
                    Id = 3,
                    Name = "News Ticker",
                    ElementType = ScreenLayoutElementType.Text,
                    TextContent = "Breaking News: HMCast 3.0 Live",
                    X = 50,
                    Y = 1000,
                    Opacity = 1.0
                }
            }
        };

        var now = DateTimeOffset.UtcNow;
        var playoutItem = new PlayoutItem
        {
            Start = now.AddMinutes(-2).UtcDateTime,
            Finish = now.AddMinutes(28).UtcDateTime
        };

        ScreenLayoutFilterResult result = _engine.GenerateFilterSteps(
            layout,
            playoutItem,
            now,
            1920,
            1080);

        result.FilterComplexSteps.Count.ShouldBe(1);
        result.FilterComplexSteps[0].ShouldContain("drawtext=text='Breaking News\\: HMCast 3.0 Live'");
        result.FilterComplexSteps[0].ShouldContain("x=50:y=1000");
    }

    [Test]
    public void GenerateFilterSteps_Should_Include_FontFile_When_ContentPath_Is_Set()
    {
        var layout = new ScreenLayout
        {
            Elements = new List<ScreenLayoutElement>
            {
                new()
                {
                    Id = 5,
                    Name = "Title with Font",
                    ElementType = ScreenLayoutElementType.Text,
                    TextContent = "Custom Font Text",
                    ContentPath = @"C:\Windows\Fonts\arial.ttf",
                    X = 100,
                    Y = 200,
                    Opacity = 1.0
                }
            }
        };

        var now = DateTimeOffset.UtcNow;
        var playoutItem = new PlayoutItem
        {
            Start = now.AddMinutes(-2).UtcDateTime,
            Finish = now.AddMinutes(28).UtcDateTime
        };

        ScreenLayoutFilterResult result = _engine.GenerateFilterSteps(
            layout,
            playoutItem,
            now,
            1920,
            1080);

        result.FilterComplexSteps.Count.ShouldBe(1);
        result.FilterComplexSteps[0].ShouldContain("fontfile='C\\:/Windows/Fonts/arial.ttf'");
        result.FilterComplexSteps[0].ShouldContain("drawtext=fontfile='C\\:/Windows/Fonts/arial.ttf':text='Custom Font Text'");
    }

    [Test]
    public void GenerateFilterSteps_Should_Generate_DrawText_For_Clock()
    {
        var layout = new ScreenLayout
        {
            Elements = new List<ScreenLayoutElement>
            {
                new()
                {
                    Id = 4,
                    Name = "On-Screen Clock",
                    ElementType = ScreenLayoutElementType.Text,
                    TextContent = "{clock}",
                    X = 0.85,
                    Y = 0.08,
                    Opacity = 0.95
                }
            }
        };

        var now = DateTimeOffset.UtcNow;
        var playoutItem = new PlayoutItem
        {
            Start = now.AddMinutes(-2).UtcDateTime,
            Finish = now.AddMinutes(28).UtcDateTime
        };

        ScreenLayoutFilterResult result = _engine.GenerateFilterSteps(
            layout,
            playoutItem,
            now,
            1920,
            1080);

        result.FilterComplexSteps.Count.ShouldBe(1);
        result.FilterComplexSteps[0].ShouldContain("drawtext=text='%{localtime\\:%H\\\\:%M}'");
        // 0.85 * 1920 = 1632; 0.08 * 1080 = 86 (ou 86.4 -> 86)
        result.FilterComplexSteps[0].ShouldContain("x=1632:y=86");
    }

    [Test]
    public void GenerateFilterSteps_Should_Calculate_Same_Relative_Position_In_1080p_And_480p()
    {
        // Posição relativa: 25% horizontal (0.25) e 10% vertical (0.10)
        var layout = new ScreenLayout
        {
            Elements = new List<ScreenLayoutElement>
            {
                new()
                {
                    Id = 5,
                    Name = "Relative Position Element",
                    ElementType = ScreenLayoutElementType.Image,
                    ContentPath = "/media/badge.png",
                    X = 0.25,
                    Y = 0.10,
                    Opacity = 1.0
                },
                new()
                {
                    Id = 6,
                    Name = "Relative Text",
                    ElementType = ScreenLayoutElementType.Text,
                    TextContent = "Fixed Text",
                    X = 0.50,
                    Y = 0.80,
                    Opacity = 1.0
                }
            }
        };

        var now = DateTimeOffset.UtcNow;
        var playoutItem = new PlayoutItem
        {
            Start = now.AddMinutes(-1).UtcDateTime,
            Finish = now.AddMinutes(29).UtcDateTime
        };

        // 1080p: 1920 x 1080
        ScreenLayoutFilterResult result1080p = _engine.GenerateFilterSteps(layout, playoutItem, now, 1920, 1080);

        // 480p: 640 x 480
        ScreenLayoutFilterResult result480p = _engine.GenerateFilterSteps(layout, playoutItem, now, 640, 480);

        // Em 1080p:
        // Imagem: 0.25 * 1920 = 480, 0.10 * 1080 = 108
        // Texto: 0.50 * 1920 = 960, 0.80 * 1080 = 864
        result1080p.FilterComplexSteps[0].ShouldContain("overlay=x=480:y=108");
        result1080p.FilterComplexSteps[1].ShouldContain("x=960:y=864");

        // Em 480p:
        // Imagem: 0.25 * 640 = 160, 0.10 * 480 = 48
        // Texto: 0.50 * 640 = 320, 0.80 * 480 = 384
        result480p.FilterComplexSteps[0].ShouldContain("overlay=x=160:y=48");
        result480p.FilterComplexSteps[1].ShouldContain("x=320:y=384");

        // Verificação matemática da mesma posição relativa (480/1920 == 160/640 == 0.25)
        double ratioX1080 = 480.0 / 1920.0;
        double ratioX480 = 160.0 / 640.0;
        ratioX1080.ShouldBe(ratioX480);

        double ratioY1080 = 108.0 / 1080.0;
        double ratioY480 = 48.0 / 480.0;
        ratioY1080.ShouldBe(ratioY480);
    }

    [Test]
    public void GenerateFilterSteps_Should_Respect_ZIndex_Ordering()
    {
        var layout = new ScreenLayout
        {
            Elements = new List<ScreenLayoutElement>
            {
                new()
                {
                    Id = 10,
                    Name = "Top Layer",
                    ElementType = ScreenLayoutElementType.Text,
                    TextContent = "Layer Top",
                    ZIndex = 5,
                    X = 10,
                    Y = 10
                },
                new()
                {
                    Id = 11,
                    Name = "Bottom Layer",
                    ElementType = ScreenLayoutElementType.Image,
                    ContentPath = "/media/bg.png",
                    ZIndex = 1,
                    X = 0,
                    Y = 0
                }
            }
        };

        var now = DateTimeOffset.UtcNow;
        var playoutItem = new PlayoutItem
        {
            Start = now.AddMinutes(-1).UtcDateTime,
            Finish = now.AddMinutes(29).UtcDateTime
        };

        ScreenLayoutFilterResult result = _engine.GenerateFilterSteps(layout, playoutItem, now, 1920, 1080);

        result.FilterComplexSteps.Count.ShouldBe(2);
        // O elemento com ZIndex 1 deve ser o primeiro da lista
        result.FilterComplexSteps[0].ShouldContain("overlay=x=0:y=0");
        // O elemento com ZIndex 5 deve vir depois
        result.FilterComplexSteps[1].ShouldContain("Layer Top");
    }

    [Test]
    public void GenerateFilterSteps_Should_Respect_Fade_And_Opacity()
    {
        var layout = new ScreenLayout
        {
            Elements = new List<ScreenLayoutElement>
            {
                new()
                {
                    Id = 20,
                    Name = "Fading Text",
                    ElementType = ScreenLayoutElementType.Text,
                    TextContent = "Fade In Text",
                    Opacity = 0.8,
                    FadeInMs = 2000,
                    X = 100,
                    Y = 100
                }
            }
        };

        var now = DateTimeOffset.UtcNow;
        var playoutItem = new PlayoutItem
        {
            Start = now.AddMinutes(-1).UtcDateTime,
            Finish = now.AddMinutes(29).UtcDateTime
        };

        ScreenLayoutFilterResult result = _engine.GenerateFilterSteps(layout, playoutItem, now, 1920, 1080);

        result.FilterComplexSteps.Count.ShouldBe(1);
        result.FilterComplexSteps[0].ShouldContain("alpha='if(lt(t,2.0)");
        result.FilterComplexSteps[0].ShouldContain("*0.80");
    }

    [Test]
    public void GenerateFilterSteps_Should_Honor_Rule_Hide_On_CommercialBreak()
    {
        var element = new ScreenLayoutElement
        {
            Id = 3,
            Name = "Persistent Logo",
            ElementType = ScreenLayoutElementType.Image,
            ContentPath = "/media/logo.png",
            X = 100,
            Y = 100
        };

        var rule = new ScreenLayoutRule
        {
            Id = 1,
            ElementId = 3,
            Trigger = ScreenLayoutRuleTrigger.CommercialBreak,
            Action = ScreenLayoutRuleAction.Hide
        };

        var layout = new ScreenLayout
        {
            Elements = new List<ScreenLayoutElement> { element },
            Rules = new List<ScreenLayoutRule> { rule }
        };

        var now = DateTimeOffset.UtcNow;

        // Playout item é comercial (FillerKind != None)
        var commercialItem = new PlayoutItem
        {
            Start = now.AddMinutes(-1).UtcDateTime,
            Finish = now.AddMinutes(1).UtcDateTime,
            FillerKind = FillerKind.MidRoll
        };

        ScreenLayoutFilterResult result = _engine.GenerateFilterSteps(
            layout,
            commercialItem,
            now,
            1920,
            1080);

        // O elemento deve ser ocultado durante o intervalo comercial
        result.FilterComplexSteps.ShouldBeEmpty();
        result.AdditionalInputs.ShouldBeEmpty();
    }

    [Test]
    public void GenerateFilterSteps_Should_Honor_Rule_Show_On_ProgramStart()
    {
        var element = new ScreenLayoutElement
        {
            Id = 4,
            Name = "Intro Graphic",
            ElementType = ScreenLayoutElementType.Image,
            ContentPath = "/media/intro.png",
            X = 200,
            Y = 200
        };

        var rule = new ScreenLayoutRule
        {
            Id = 2,
            ElementId = 4,
            Trigger = ScreenLayoutRuleTrigger.ProgramStart,
            Action = ScreenLayoutRuleAction.Show,
            OffsetSeconds = 10,
            DurationSeconds = 15
        };

        var layout = new ScreenLayout
        {
            Elements = new List<ScreenLayoutElement> { element },
            Rules = new List<ScreenLayoutRule> { rule }
        };

        var now = DateTimeOffset.UtcNow;
        var playoutItem = new PlayoutItem
        {
            Start = now.AddSeconds(-5).UtcDateTime,
            Finish = now.AddMinutes(30).UtcDateTime,
            FillerKind = FillerKind.None
        };

        ScreenLayoutFilterResult result = _engine.GenerateFilterSteps(
            layout,
            playoutItem,
            now,
            1920,
            1080);

        result.FilterComplexSteps.Count.ShouldBe(1);
        result.FilterComplexSteps[0].ShouldContain(":enable='between(t,10.0,25.0)'");
    }

    [Test]
    public void CustomPage_When_Render_Is_Pending_Should_Not_Add_Filters_And_Not_Block_Stream()
    {
        var renderer = Substitute.For<ICustomPageRenderer>();
        renderer.GetCachedResult(Arg.Any<CustomPageRenderRequest>())
            .Returns(new CustomPageRenderResult("test_hash", CustomPageRenderStatus.Pending, null, false));

        var engine = new ScreenLayoutEngine(renderer, _logger);

        var element = new ScreenLayoutElement
        {
            Id = 1,
            Name = "PendingCustomPage",
            ElementType = ScreenLayoutElementType.CustomPage,
            HtmlContent = "<div>Loading...</div>",
            CssContent = "div { color: red; }",
            X = 0,
            Y = 0
        };

        var layout = new ScreenLayout
        {
            Elements = new List<ScreenLayoutElement> { element }
        };

        var now = DateTimeOffset.UtcNow;
        var playoutItem = new PlayoutItem
        {
            Start = now.AddMinutes(-5).UtcDateTime,
            Finish = now.AddMinutes(25).UtcDateTime,
            FillerKind = FillerKind.None
        };

        ScreenLayoutFilterResult result = engine.GenerateFilterSteps(
            layout,
            playoutItem,
            now,
            1920,
            1080);

        // O elemento não deve gerar inputs nem filtros para não bloquear a transmissão
        result.FilterComplexSteps.Count.ShouldBe(0);
        result.AdditionalInputs.Count.ShouldBe(0);
        result.AdditionalInputOptions.Count.ShouldBe(0);
    }

    [Test]
    public void CustomPage_When_Ready_Static_Image_Should_Add_Overlay_Filter()
    {
        var tempPng = System.IO.Path.GetTempFileName();
        System.IO.File.WriteAllText(tempPng, "fake_png");

        try
        {
            var renderer = Substitute.For<ICustomPageRenderer>();
            renderer.GetCachedResult(Arg.Any<CustomPageRenderRequest>())
                .Returns(new CustomPageRenderResult("static_hash", CustomPageRenderStatus.Ready, tempPng, IsVideo: false));

            var engine = new ScreenLayoutEngine(renderer, _logger);

            var element = new ScreenLayoutElement
            {
                Id = 1,
                Name = "StaticCustomPage",
                ElementType = ScreenLayoutElementType.CustomPage,
                HtmlContent = "<div>Title</div>",
                CssContent = "div { color: white; }",
                X = 0.1,
                Y = 0.2
            };

            var layout = new ScreenLayout
            {
                Elements = new List<ScreenLayoutElement> { element }
            };

            var now = DateTimeOffset.UtcNow;
            var playoutItem = new PlayoutItem
            {
                Start = now.AddMinutes(-5).UtcDateTime,
                Finish = now.AddMinutes(25).UtcDateTime,
                FillerKind = FillerKind.None
            };

            ScreenLayoutFilterResult result = engine.GenerateFilterSteps(
                layout,
                playoutItem,
                now,
                1920,
                1080);

            result.AdditionalInputs.Count.ShouldBe(1);
            result.AdditionalInputs[0].ShouldBe(tempPng);
            result.AdditionalInputOptions[0].ShouldBe(string.Empty);
            result.FilterComplexSteps.Count.ShouldBe(1);
            result.FilterComplexSteps[0].ShouldContain("overlay=");
            result.FilterComplexSteps[0].ShouldNotContain("repeat");
        }
        finally
        {
            if (System.IO.File.Exists(tempPng))
            {
                System.IO.File.Delete(tempPng);
            }
        }
    }

    [Test]
    public void CustomPage_When_Ready_Animated_Video_Should_Add_Video_Loop_Filter()
    {
        var tempMov = System.IO.Path.GetTempFileName();
        System.IO.File.WriteAllText(tempMov, "fake_mov");

        try
        {
            var renderer = Substitute.For<ICustomPageRenderer>();
            renderer.GetCachedResult(Arg.Any<CustomPageRenderRequest>())
                .Returns(new CustomPageRenderResult("anim_hash", CustomPageRenderStatus.Ready, tempMov, IsVideo: true));

            var engine = new ScreenLayoutEngine(renderer, _logger);

            var element = new ScreenLayoutElement
            {
                Id = 2,
                Name = "AnimatedCustomPage",
                ElementType = ScreenLayoutElementType.CustomPage,
                HtmlContent = "<div class='pulse'>Logo</div>",
                CssContent = "@keyframes pulse { 0% { opacity: 0; } 100% { opacity: 1; } }",
                AnimationDurationSeconds = 2,
                AnimationFps = 30,
                X = 0.05,
                Y = 0.05
            };

            var layout = new ScreenLayout
            {
                Elements = new List<ScreenLayoutElement> { element }
            };

            var now = DateTimeOffset.UtcNow;
            var playoutItem = new PlayoutItem
            {
                Start = now.AddMinutes(-5).UtcDateTime,
                Finish = now.AddMinutes(25).UtcDateTime,
                FillerKind = FillerKind.None
            };

            ScreenLayoutFilterResult result = engine.GenerateFilterSteps(
                layout,
                playoutItem,
                now,
                1920,
                1080);

            result.AdditionalInputs.Count.ShouldBe(1);
            result.AdditionalInputs[0].ShouldBe(tempMov);
            result.AdditionalInputOptions[0].ShouldBe("-stream_loop -1");
            result.FilterComplexSteps.Count.ShouldBe(1);
            result.FilterComplexSteps[0].ShouldContain("eof_action=repeat:shortest=0");
        }
        finally
        {
            if (System.IO.File.Exists(tempMov))
            {
                System.IO.File.Delete(tempMov);
            }
        }
    }
}
