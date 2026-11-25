using System.Globalization;
using ErsatzTV.Application.Streaming;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Streaming;
using ErsatzTV.Core.Next;
using NSubstitute;
using NUnit.Framework;
using Shouldly;
using Playout = ErsatzTV.Core.Domain.Playout;

namespace ErsatzTV.Tests.ScreenLayouts;

[TestFixture]
public class ScreenLayoutNextIntegrationTests
{
    private string _tempImage;
    private string _tempVideo;
    private string _tempTextPng;
    private string _tempCustomPagePng;
    private string _tempCustomPageMov;

    [SetUp]
    public void SetUp()
    {
        _tempImage = Path.GetTempFileName() + ".png";
        _tempVideo = Path.GetTempFileName() + ".mp4";
        _tempTextPng = Path.GetTempFileName() + ".png";
        _tempCustomPagePng = Path.GetTempFileName() + ".png";
        _tempCustomPageMov = Path.GetTempFileName() + ".mov";

        File.WriteAllText(_tempImage, "fake image content");
        File.WriteAllText(_tempVideo, "fake video content");
        File.WriteAllText(_tempTextPng, "fake text png content");
        File.WriteAllText(_tempCustomPagePng, "fake custom page png");
        File.WriteAllText(_tempCustomPageMov, "fake custom page mov");
    }

    [TearDown]
    public void TearDown()
    {
        if (File.Exists(_tempImage)) File.Delete(_tempImage);
        if (File.Exists(_tempVideo)) File.Delete(_tempVideo);
        if (File.Exists(_tempTextPng)) File.Delete(_tempTextPng);
        if (File.Exists(_tempCustomPagePng)) File.Delete(_tempCustomPagePng);
        if (File.Exists(_tempCustomPageMov)) File.Delete(_tempCustomPageMov);
    }

    [Test]
    public void Element_Image_Should_Map_To_GraphicsLayer_Media_With_Correct_Properties()
    {
        var element = new ScreenLayoutElement
        {
            Id = 1,
            ScreenLayoutId = 10,
            Name = "Logo Image",
            ElementType = ScreenLayoutElementType.Image,
            ContentPath = _tempImage,
            X = 192,  // 10% de 1920
            Y = 108,  // 10% de 1080
            Width = 384, // 20% de 1920
            Height = 216,
            Opacity = 0.9,
            ZIndex = 1
        };

        GraphicsLayer layer = ChannelConfigConverter.ToGraphicsLayerStatic(element);

        layer.ShouldNotBeNull();
        layer.Kind.ShouldBe(GraphicsLayerKind.Media);
        layer.Location.ShouldBe(GraphicsLocation.TopLeft);
        layer.Source.ShouldNotBeNull();
        layer.Source.SourceType.ShouldBe(SourceType.Local);
        layer.Source.Path.ShouldBe(_tempImage);
        layer.HorizontalMarginPercent.ShouldBe(10.0);
        layer.VerticalMarginPercent.ShouldBe(10.0);
        layer.WidthPercent.ShouldBe(20.0);
        layer.OpacityPercent.ShouldBe(90.0);
    }

    [Test]
    public void Element_Video_Should_Map_To_GraphicsLayer_Media_With_Correct_Properties()
    {
        var element = new ScreenLayoutElement
        {
            Id = 2,
            ScreenLayoutId = 10,
            Name = "Animated Overlay Video",
            ElementType = ScreenLayoutElementType.Video,
            ContentPath = _tempVideo,
            X = 0.05, // 5% normalizado
            Y = 0.05, // 5% normalizado
            Width = 0.25, // 25% normalizado
            Height = 0.25,
            Opacity = 0.8,
            ZIndex = 2
        };

        GraphicsLayer layer = ChannelConfigConverter.ToGraphicsLayerStatic(element);

        layer.ShouldNotBeNull();
        layer.Kind.ShouldBe(GraphicsLayerKind.Media);
        layer.Location.ShouldBe(GraphicsLocation.TopLeft);
        layer.Source.ShouldNotBeNull();
        layer.Source.SourceType.ShouldBe(SourceType.Local);
        layer.Source.Path.ShouldBe(_tempVideo);
        layer.HorizontalMarginPercent.ShouldBe(5.0);
        layer.VerticalMarginPercent.ShouldBe(5.0);
        layer.WidthPercent.ShouldBe(25.0);
        layer.OpacityPercent.ShouldBe(80.0);
    }

    [Test]
    public void Element_Text_Should_Map_To_GraphicsLayer_Media_With_Rendered_Png_Path()
    {
        var element = new ScreenLayoutElement
        {
            Id = 3,
            ScreenLayoutId = 10,
            Name = "Live Text Banner",
            ElementType = ScreenLayoutElementType.Text,
            ContentPath = _tempTextPng,
            TextContent = "HMCast Ao Vivo",
            X = 0.15,
            Y = 0.02,
            Width = 0.3,
            Opacity = 1.0,
            ZIndex = 3
        };

        GraphicsLayer layer = ChannelConfigConverter.ToGraphicsLayerStatic(element);

        layer.ShouldNotBeNull();
        layer.Kind.ShouldBe(GraphicsLayerKind.Media);
        layer.Location.ShouldBe(GraphicsLocation.TopLeft);
        layer.Source.ShouldNotBeNull();
        layer.Source.SourceType.ShouldBe(SourceType.Local);
        layer.Source.Path.ShouldBe(_tempTextPng);
        layer.HorizontalMarginPercent.ShouldBe(15.0);
        layer.VerticalMarginPercent.ShouldBe(2.0);
        layer.WidthPercent.ShouldBe(30.0);
        layer.OpacityPercent.ShouldBe(100.0);
    }

    [Test]
    public void Element_CustomPage_Static_Ready_Should_Map_To_GraphicsLayer_Media_With_Png_Path()
    {
        var customPageRenderer = Substitute.For<ICustomPageRenderer>();
        var element = new ScreenLayoutElement
        {
            Id = 4,
            ScreenLayoutId = 10,
            Name = "Weather Widget Static",
            ElementType = ScreenLayoutElementType.CustomPage,
            HtmlContent = "<div>Clima</div>",
            CssContent = "div { color: white; }",
            AnimationDurationSeconds = null,
            X = 0.7,
            Y = 0.1,
            Width = 0.25,
            Opacity = 0.95,
            ZIndex = 4
        };

        customPageRenderer.GetCachedResult(Arg.Any<CustomPageRenderRequest>())
            .Returns(new CustomPageRenderResult("weatherhash", CustomPageRenderStatus.Ready, _tempCustomPagePng, IsVideo: false));

        GraphicsLayer layer = ChannelConfigConverter.ToGraphicsLayerStatic(element, customPageRenderer: customPageRenderer);

        layer.ShouldNotBeNull();
        layer.Kind.ShouldBe(GraphicsLayerKind.Media);
        layer.Source.ShouldNotBeNull();
        layer.Source.Path.ShouldBe(_tempCustomPagePng);
        layer.HorizontalMarginPercent.ShouldBe(70.0);
        layer.VerticalMarginPercent.ShouldBe(10.0);
        layer.WidthPercent.ShouldBe(25.0);
        layer.OpacityPercent.ShouldBe(95.0);
    }

    [Test]
    public void Element_CustomPage_Animated_Ready_Should_Map_To_GraphicsLayer_Media_With_Mov_Path()
    {
        var customPageRenderer = Substitute.For<ICustomPageRenderer>();
        var element = new ScreenLayoutElement
        {
            Id = 5,
            ScreenLayoutId = 10,
            Name = "Lower Third Animated",
            ElementType = ScreenLayoutElementType.CustomPage,
            HtmlContent = "<marquee>Plantao</marquee>",
            CssContent = "",
            AnimationDurationSeconds = 5,
            AnimationFps = 30,
            X = 0.05,
            Y = 0.85,
            Width = 0.9,
            Opacity = 1.0,
            ZIndex = 5
        };

        customPageRenderer.GetCachedResult(Arg.Any<CustomPageRenderRequest>())
            .Returns(new CustomPageRenderResult("animhash", CustomPageRenderStatus.Ready, _tempCustomPageMov, IsVideo: true));

        GraphicsLayer layer = ChannelConfigConverter.ToGraphicsLayerStatic(element, customPageRenderer: customPageRenderer);

        layer.ShouldNotBeNull();
        layer.Kind.ShouldBe(GraphicsLayerKind.Media);
        layer.Source.ShouldNotBeNull();
        layer.Source.Path.ShouldBe(_tempCustomPageMov);
        layer.HorizontalMarginPercent.ShouldBe(5.0);
        layer.VerticalMarginPercent.ShouldBe(85.0);
        layer.WidthPercent.ShouldBe(90.0);
    }

    [Test]
    public void Element_CustomPage_Not_Ready_Should_Be_Defensively_Ignored_Returning_Null()
    {
        var customPageRenderer = Substitute.For<ICustomPageRenderer>();
        var element = new ScreenLayoutElement
        {
            Id = 6,
            ScreenLayoutId = 10,
            Name = "Pending Widget",
            ElementType = ScreenLayoutElementType.CustomPage,
            HtmlContent = "<div>Pendente</div>",
            X = 0.1,
            Y = 0.1
        };

        customPageRenderer.GetCachedResult(Arg.Any<CustomPageRenderRequest>())
            .Returns(new CustomPageRenderResult("pendinghash", CustomPageRenderStatus.Pending, null, IsVideo: false));

        GraphicsLayer layer = ChannelConfigConverter.ToGraphicsLayerStatic(element, customPageRenderer: customPageRenderer);

        // Elemento com renderização pendente/incompleta não entra na lista para não derrubar a transmissão
        layer.ShouldBeNull();
    }

    [Test]
    public void Precedence_ScheduleItem_Should_Override_Playout_And_Channel()
    {
        var channelLayout = new ScreenLayout { Id = 101, Name = "Channel Layout" };
        var playoutLayout = new ScreenLayout { Id = 102, Name = "Playout Layout" };
        var scheduleItemLayout = new ScreenLayout { Id = 103, Name = "ScheduleItem Layout" };

        var channel = new Channel(Guid.NewGuid()) { Mode = ChannelMode.Television, ScreenLayout = channelLayout };
        var playout = new Playout { ScreenLayout = playoutLayout };
        var scheduleItem = new ProgramScheduleItem { ScreenLayout = scheduleItemLayout };

        ScreenLayout resolved = SyncNextPlayoutHandler.ResolveEffectiveLayout(scheduleItem, playout, channel);

        resolved.ShouldNotBeNull();
        resolved.Id.ShouldBe(103);
        resolved.Name.ShouldBe("ScheduleItem Layout");
    }

    [Test]
    public void Precedence_Playout_Should_Override_Channel_When_ScheduleItem_Has_No_Layout()
    {
        var channelLayout = new ScreenLayout { Id = 101, Name = "Channel Layout" };
        var playoutLayout = new ScreenLayout { Id = 102, Name = "Playout Layout" };

        var channel = new Channel(Guid.NewGuid()) { Mode = ChannelMode.Television, ScreenLayout = channelLayout };
        var playout = new Playout { ScreenLayout = playoutLayout };
        var scheduleItem = new ProgramScheduleItem { ScreenLayout = null };

        ScreenLayout resolved = SyncNextPlayoutHandler.ResolveEffectiveLayout(scheduleItem, playout, channel);

        resolved.ShouldNotBeNull();
        resolved.Id.ShouldBe(102);
        resolved.Name.ShouldBe("Playout Layout");
    }

    [Test]
    public void Precedence_Channel_Should_Be_Used_When_ScheduleItem_And_Playout_Have_No_Layout()
    {
        var channelLayout = new ScreenLayout { Id = 101, Name = "Channel Layout" };

        var channel = new Channel(Guid.NewGuid()) { Mode = ChannelMode.Television, ScreenLayout = channelLayout };
        var playout = new Playout { ScreenLayout = null };
        var scheduleItem = new ProgramScheduleItem { ScreenLayout = null };

        ScreenLayout resolved = SyncNextPlayoutHandler.ResolveEffectiveLayout(scheduleItem, playout, channel);

        resolved.ShouldNotBeNull();
        resolved.Id.ShouldBe(101);
        resolved.Name.ShouldBe("Channel Layout");
    }

    [Test]
    public void Precedence_Radio_Channel_Should_Never_Return_ScreenLayout()
    {
        var channelLayout = new ScreenLayout { Id = 101, Name = "Channel Layout" };
        var scheduleItemLayout = new ScreenLayout { Id = 103, Name = "ScheduleItem Layout" };

        var radioChannel = new Channel(Guid.NewGuid()) { Mode = ChannelMode.Radio, ScreenLayout = channelLayout };
        var playout = new Playout { ScreenLayout = channelLayout };
        var scheduleItem = new ProgramScheduleItem { ScreenLayout = scheduleItemLayout };

        ScreenLayout resolved = SyncNextPlayoutHandler.ResolveEffectiveLayout(scheduleItem, playout, radioChannel);
        resolved.ShouldBeNull();

        var layers = SyncNextPlayoutHandler.BuildGraphicsLayers(radioChannel, playout, scheduleItem);
        layers.ShouldBeNull();
    }

    [Test]
    public void Layer_Ordering_Should_Be_Sorted_By_ZIndex_Ascending()
    {
        var layout = new ScreenLayout
        {
            Id = 200,
            Name = "Multi Layer Layout",
            Elements =
            [
                new ScreenLayoutElement { Id = 1, ElementType = ScreenLayoutElementType.Image, ContentPath = _tempImage, ZIndex = 50 },
                new ScreenLayoutElement { Id = 2, ElementType = ScreenLayoutElementType.Video, ContentPath = _tempVideo, ZIndex = 10 },
                new ScreenLayoutElement { Id = 3, ElementType = ScreenLayoutElementType.Text, ContentPath = _tempTextPng, ZIndex = 100 },
                new ScreenLayoutElement { Id = 4, ElementType = ScreenLayoutElementType.Image, ContentPath = _tempImage, ZIndex = 1 }
            ]
        };

        var layers = SyncNextPlayoutHandler.BuildGraphicsLayers(layout);

        layers.ShouldNotBeNull();
        layers.Count.ShouldBe(4);
        layers[0].Source.Path.ShouldBe(_tempImage); // ZIndex 1
        layers[1].Source.Path.ShouldBe(_tempVideo); // ZIndex 10
        layers[2].Source.Path.ShouldBe(_tempImage); // ZIndex 50
        layers[3].Source.Path.ShouldBe(_tempTextPng); // ZIndex 100
    }

    [Test]
    public void Consolidated_PlayoutItem_Receives_All_4_Element_Types()
    {
        var customPageRenderer = Substitute.For<ICustomPageRenderer>();
        customPageRenderer.GetCachedResult(Arg.Any<CustomPageRenderRequest>())
            .Returns(new CustomPageRenderResult("cp_hash", CustomPageRenderStatus.Ready, _tempCustomPagePng, IsVideo: false));

        var layout = new ScreenLayout
        {
            Id = 300,
            Name = "Complete 4 Types Layout",
            Elements =
            [
                new ScreenLayoutElement { Id = 1, ElementType = ScreenLayoutElementType.Image, ContentPath = _tempImage, ZIndex = 1 },
                new ScreenLayoutElement { Id = 2, ElementType = ScreenLayoutElementType.Video, ContentPath = _tempVideo, ZIndex = 2 },
                new ScreenLayoutElement { Id = 3, ElementType = ScreenLayoutElementType.Text, ContentPath = _tempTextPng, ZIndex = 3 },
                new ScreenLayoutElement { Id = 4, ElementType = ScreenLayoutElementType.CustomPage, ContentPath = _tempCustomPagePng, ZIndex = 4 }
            ]
        };

        var layers = SyncNextPlayoutHandler.BuildGraphicsLayers(layout, customPageRenderer);

        layers.ShouldNotBeNull();
        layers.Count.ShouldBe(4);
        layers[0].Kind.ShouldBe(GraphicsLayerKind.Media);
        layers[0].Source.Path.ShouldBe(_tempImage);
        layers[1].Kind.ShouldBe(GraphicsLayerKind.Media);
        layers[1].Source.Path.ShouldBe(_tempVideo);
        layers[2].Kind.ShouldBe(GraphicsLayerKind.Media);
        layers[2].Source.Path.ShouldBe(_tempTextPng);
        layers[3].Kind.ShouldBe(GraphicsLayerKind.Media);
        layers[3].Source.Path.ShouldBe(_tempCustomPagePng);
    }
}
