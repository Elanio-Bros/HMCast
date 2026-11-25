using System.Text.RegularExpressions;
using ErsatzTV.Application.Channels;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Application.Streaming;
using ErsatzTV.Controllers;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Next;
using ErsatzTV.Core.Next.Config;
using ErsatzTV.Infrastructure.Data;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Tests.Streaming;

[TestFixture]
public class SmokeProtectionEngineTests
{
    [TestCase("live000000.ts", 0)]
    [TestCase("live000004.ts", 4)]
    [TestCase("live000120.ts", 120)]
    [TestCase("D:\\temp\\live000999.ts", 999)]
    [TestCase("invalid_file.ts", 0)]
    public void IptvController_SegmentIndexRegex_Extracts_Correct_Index(string filename, int expectedIndex)
    {
        int segmentIndex = IptvController.ExtractSegmentIndex(filename);
        segmentIndex.ShouldBe(expectedIndex);
    }

    [Test]
    public void ChannelConfigConverter_ToGraphicsLayerStatic_Sets_Path_And_Uri_Correctly()
    {
        var element = new ScreenLayoutElement
        {
            Id = 42,
            ScreenLayoutId = 10,
            ElementType = ScreenLayoutElementType.Image,
            ContentPath = "/media/test_overlay_red.png",
            X = 100,
            Y = 50,
            Width = 200,
            Height = 100,
            Opacity = 0.85
        };

        GraphicsLayer layer = ChannelConfigConverter.ToGraphicsLayerStatic(element);

        layer.ShouldNotBeNull();
        layer.Kind.ShouldBe(GraphicsLayerKind.Media);
        layer.Location.ShouldBe(GraphicsLocation.TopLeft);
        layer.Source.ShouldNotBeNull();
        layer.Source.SourceType.ShouldBe(SourceType.Local);
        layer.Source.Path.ShouldBe("/media/test_overlay_red.png");
        layer.Source.Uri.ShouldBe("/media/test_overlay_red.png");
        layer.OpacityPercent.ShouldBe(85.0);
        layer.HorizontalMarginPercent.ShouldBe(Math.Round((100.0 / 1920.0) * 100.0, 2));
        layer.VerticalMarginPercent.ShouldBe(Math.Round((50.0 / 1080.0) * 100.0, 2));
    }

    [Test]
    public void ChannelConfigConverter_ToGraphicsLayerStatic_For_Text_Element_Uses_ContentPath_When_Available()
    {
        string tempTextPng = Path.GetTempFileName();
        try
        {
            File.WriteAllText(tempTextPng, "dummy png");
            var element = new ScreenLayoutElement
            {
                Id = 99,
                ScreenLayoutId = 12,
                ElementType = ScreenLayoutElementType.Text,
                ContentPath = tempTextPng,
                X = 0.1,
                Y = 0.2,
                Opacity = 1.0
            };

            GraphicsLayer layer = ChannelConfigConverter.ToGraphicsLayerStatic(element);

            layer.ShouldNotBeNull();
            layer.Source.ShouldNotBeNull();
            layer.Source.Path.ShouldBe(tempTextPng);
            layer.Source.Uri.ShouldBe(tempTextPng);
            layer.HorizontalMarginPercent.ShouldBe(10.0);
            layer.VerticalMarginPercent.ShouldBe(20.0);
            layer.OpacityPercent.ShouldBe(100.0);
        }
        finally
        {
            if (File.Exists(tempTextPng))
            {
                File.Delete(tempTextPng);
            }
        }
    }

    [Test]
    public void ScreenLayout_Elements_Can_Be_Converted_To_Graphics_Layers_Collection()
    {
        string tempTextPng = Path.GetTempFileName();
        try
        {
            File.WriteAllText(tempTextPng, "dummy png");
            var layout = new ScreenLayout
            {
                Id = 1,
                Name = "Test Layout",
                Elements =
                [
                    new ScreenLayoutElement
                    {
                        Id = 1,
                        ScreenLayoutId = 1,
                        ElementType = ScreenLayoutElementType.Image,
                        ContentPath = "/media/img.png",
                        X = 10,
                        Y = 10,
                        Opacity = 1.0
                    },
                    new ScreenLayoutElement
                    {
                        Id = 2,
                        ScreenLayoutId = 1,
                        ElementType = ScreenLayoutElementType.Text,
                        ContentPath = tempTextPng,
                        X = 20,
                        Y = 20,
                        Opacity = 0.5
                    }
                ]
            };

            var layers = layout.Elements.Select(e => ChannelConfigConverter.ToGraphicsLayerStatic(e)).ToList();

            layers.Count.ShouldBe(2);
            layers[0].Source.Path.ShouldBe("/media/img.png");
            layers[1].Source.Path.ShouldBe(tempTextPng);
            layers[1].OpacityPercent.ShouldBe(50.0);
        }
        finally
        {
            if (File.Exists(tempTextPng))
            {
                File.Delete(tempTextPng);
            }
        }
    }

    [Test]
    public void Radio_FFmpegProfile_Has_Minimum_Resolution_Less_Or_Equal_To_320x180_And_Low_Bitrate()
    {
        var minRes = new Resolution { Width = 320, Height = 180, Name = "180p" };
        FFmpegProfile radioProfile = SmokeTestDbSeeder.CreateRadioProfile(minRes);

        radioProfile.ShouldNotBeNull();
        radioProfile.Resolution.Width.ShouldBeLessThanOrEqualTo(320);
        radioProfile.Resolution.Height.ShouldBeLessThanOrEqualTo(180);
        radioProfile.FrameRate.ShouldBe("10");
        radioProfile.VideoFormat.ShouldBe(FFmpegProfileVideoFormat.H264);
        radioProfile.AudioFormat.ShouldBe(FFmpegProfileAudioFormat.Aac);
        radioProfile.VideoBitrate.ShouldBe(64);
        radioProfile.AudioBitrate.ShouldBe(192);
    }

    [Test]
    public void SyncNextPlayoutHandler_BuildGraphicsLayers_Attaches_ScreenLayout_Elements_To_Graphics()
    {
        var layout = new ScreenLayout
        {
            Id = 5,
            Name = "Channel Layout",
            Elements =
            [
                new ScreenLayoutElement
                {
                    Id = 1,
                    ScreenLayoutId = 5,
                    ElementType = ScreenLayoutElementType.Image,
                    ContentPath = "/media/logo.png",
                    ZIndex = 2
                },
                new ScreenLayoutElement
                {
                    Id = 2,
                    ScreenLayoutId = 5,
                    ElementType = ScreenLayoutElementType.Image,
                    ContentPath = "/media/bg.png",
                    ZIndex = 1
                }
            ]
        };

        var tvChannel = new Channel(Guid.NewGuid())
        {
            Number = "1",
            Mode = ChannelMode.Television,
            ScreenLayout = layout
        };

        var radioChannel = new Channel(Guid.NewGuid())
        {
            Number = "2",
            Mode = ChannelMode.Radio,
            ScreenLayout = layout
        };

        var noLayoutChannel = new Channel(Guid.NewGuid())
        {
            Number = "3",
            Mode = ChannelMode.Television,
            ScreenLayout = null
        };

        // Canal TV com layout deve gerar camadas ordenadas por ZIndex
        var tvGraphics = SyncNextPlayoutHandler.BuildGraphicsLayers(tvChannel);
        tvGraphics.ShouldNotBeNull();
        tvGraphics.Count.ShouldBe(2);
        tvGraphics[0].Source.Path.ShouldBe("/media/bg.png"); // ZIndex 1 primeiro
        tvGraphics[1].Source.Path.ShouldBe("/media/logo.png"); // ZIndex 2 depois

        // Canal Rádio não deve gerar graphics
        var radioGraphics = SyncNextPlayoutHandler.BuildGraphicsLayers(radioChannel);
        radioGraphics.ShouldBeNull();

        // Canal sem layout não deve gerar graphics
        var noLayoutGraphics = SyncNextPlayoutHandler.BuildGraphicsLayers(noLayoutChannel);
        noLayoutGraphics.ShouldBeNull();
    }
}
