using System;
using System.Collections.Generic;
using System.Data.Common;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Application.ScreenLayouts.Commands;
using ErsatzTV.Application.Streaming;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Rendering;
using ErsatzTV.Core.Interfaces.Streaming;
using ErsatzTV.Core.Next;
using ErsatzTV.Core.Rendering;
using ErsatzTV.Infrastructure;
using ErsatzTV.Infrastructure.Data;
using LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NUnit.Framework;
using Shouldly;
using SkiaSharp;

namespace ErsatzTV.Tests.ScreenLayouts;

[TestFixture]
public class ScreenLayoutPngRendererTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private ICustomPageRenderer _customPageRenderer;
    private IScreenLayoutPngRenderer _pngRenderer;

    [SetUp]
    public async Task SetUp()
    {
        _connection = new SqliteConnection("Filename=:memory:");
        await _connection.OpenAsync();

        TvContext.IsSqlite = true;
        TvContext.LastInsertedRowId = "last_insert_rowid()";
        TvContext.CaseInsensitiveCollation = "NOCASE";

        _contextOptions = new DbContextOptionsBuilder<TvContext>()
            .UseSqlite(_connection)
            .Options;

        _contextFactory = new TestDbContextFactory(_contextOptions);

        await using TvContext dbContext = _contextFactory.CreateDbContext();
        await dbContext.Database.EnsureCreatedAsync();

        _customPageRenderer = Substitute.For<ICustomPageRenderer>();
        _pngRenderer = new ScreenLayoutPngRenderer(_customPageRenderer);
    }

    [TearDown]
    public async Task TearDown()
    {
        await _connection.DisposeAsync();
    }

    [Test]
    public async Task RenderTextElement_WithText_ShouldGenerateTransparentPngWithWhitePixels()
    {
        var element = new ScreenLayoutElement
        {
            Id = 999,
            ScreenLayoutId = 888,
            Name = "LogoText",
            ElementType = ScreenLayoutElementType.Text,
            TextContent = "HMCast",
            Opacity = 1.0,
            Width = 200,
            Height = 50
        };

        string path = await _pngRenderer.RenderTextElement(element, 200, 50);

        File.Exists(path).ShouldBeTrue();
        string expectedPath = ScreenLayoutPngRenderer.GetOverlayPngPath(element);
        Path.GetFullPath(path).ShouldBe(Path.GetFullPath(expectedPath));

        using var codec = SKCodec.Create(path);
        codec.ShouldNotBeNull();
        using var bitmap = SKBitmap.Decode(codec);
        bitmap.ShouldNotBeNull();
        bitmap.Width.ShouldBe(200);
        bitmap.Height.ShouldBe(50);

        bool hasTransparentPixels = false;
        bool hasWhitePixels = false;

        for (int x = 0; x < bitmap.Width; x++)
        {
            for (int y = 0; y < bitmap.Height; y++)
            {
                SKColor pixel = bitmap.GetPixel(x, y);
                if (pixel.Alpha == 0)
                {
                    hasTransparentPixels = true;
                }
                else if (pixel.Alpha > 0 && pixel.Red > 200 && pixel.Green > 200 && pixel.Blue > 200)
                {
                    hasWhitePixels = true;
                }
            }
        }

        hasTransparentPixels.ShouldBeTrue("O PNG deve conter pixels com canal alfa zero (fundo transparente).");
        hasWhitePixels.ShouldBeTrue("O PNG deve conter pixels com texto branco (alfa > 0, RGB > 200).");
    }

    [Test]
    public void ToGraphicsLayer_WithTextElement_ShouldProduceMediaGraphicsLayerPointingToPng()
    {
        var element = new ScreenLayoutElement
        {
            Id = 42,
            ScreenLayoutId = 10,
            Name = "ClockOverlay",
            ElementType = ScreenLayoutElementType.Text,
            TextContent = "12:00",
            X = 96,
            Y = 54,
            Opacity = 0.9
        };

        GraphicsLayer layer = ChannelConfigConverter.ToGraphicsLayerStatic(element);

        layer.Kind.ShouldBe(GraphicsLayerKind.Media);
        layer.Location.ShouldBe(GraphicsLocation.TopLeft);
        layer.Source.ShouldNotBeNull();
        layer.Source.SourceType.ShouldBe(SourceType.Local);
        layer.Source.Uri.ShouldEndWith(Path.Combine("10", "42.png"));
        layer.OpacityPercent.ShouldBe(90.0);
        layer.HorizontalMarginPercent.ShouldBe(5.0);
        layer.VerticalMarginPercent.ShouldBe(5.0);

        // Validar serialização JSON do playout com os converters do Next
        string json = JsonSerializer.Serialize(layer, ErsatzTV.Core.Next.Converter.Settings);
        json.ShouldContain("\"kind\":\"media\"");
        json.ShouldNotContain("text_content");
        json.ShouldNotContain("drawtext");
    }

    [Test]
    public async Task RenderCustomPage_WhenCustomPageRendererPresent_ShouldDelegateToIt()
    {
        var element = new ScreenLayoutElement
        {
            Id = 5,
            ScreenLayoutId = 1,
            ElementType = ScreenLayoutElementType.CustomPage,
            HtmlContent = "<div>Page</div>",
            CssContent = "div { color: red; }",
            AnimationDurationSeconds = 10,
            AnimationFps = 60
        };

        var expectedResult = new CustomPageRenderResult(
            "hash123",
            CustomPageRenderStatus.Ready,
            "C:\\path\\custom.mp4",
            true);

        _customPageRenderer.RenderAsync(Arg.Any<CustomPageRenderRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(expectedResult));

        string path = await _pngRenderer.RenderCustomPage(element, 1920, 1080);

        path.ShouldBe("C:\\path\\custom.mp4");
        await _customPageRenderer.Received(1).RenderAsync(
            Arg.Is<CustomPageRenderRequest>(r =>
                r.HtmlContent == "<div>Page</div>" &&
                r.CssContent == "div { color: red; }" &&
                r.AnimationFps == 60 &&
                r.Width == 1920 &&
                r.Height == 1080),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task SaveScreenLayout_WithTextElement_MustCallPngRenderer_D14_MutationProof()
    {
        var mockRenderer = Substitute.For<IScreenLayoutPngRenderer>();
        var handler = new SaveScreenLayoutHandler(
            new ErsatzTV.Infrastructure.Data.Repositories.ScreenLayoutRepository(_contextFactory),
            _customPageRenderer,
            mockRenderer);

        var request = new SaveScreenLayout(
            0,
            "Layout Com Texto",
            "16:9",
            new List<ScreenLayoutElementDto>
            {
                new()
                {
                    Name = "Texto 1",
                    ElementType = ScreenLayoutElementType.Text,
                    TextContent = "HMCast Ao Vivo",
                    X = 0.1,
                    Y = 0.1,
                    Width = 0.2,
                    Height = 0.05,
                    Opacity = 1.0
                }
            });

        Either<BaseError, int> result = await handler.Handle(request, CancellationToken.None);
        result.IsRight.ShouldBeTrue();

        // Prova D14: comprovar que o renderizador de texto foi efetivamente invocado
        await mockRenderer.Received(1).RenderTextElement(
            Arg.Is<ScreenLayoutElement>(el =>
                el.ElementType == ScreenLayoutElementType.Text &&
                el.TextContent == "HMCast Ao Vivo"),
            Arg.Any<int>(),
            Arg.Any<int>());
    }

    private sealed class TestDbContextFactory(DbContextOptions<TvContext> options) : IDbContextFactory<TvContext>
    {
        public TvContext CreateDbContext() =>
            new(options, NullLoggerFactory.Instance, new SlowQueryInterceptor(NullLogger<SlowQueryInterceptor>.Instance));

        public Task<TvContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }
}
