using System;
using System.IO;
using System.Threading.Tasks;
using CliWrap;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Streaming;
using ErsatzTV.Infrastructure.Streaming;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NUnit.Framework;
using Shouldly;
using SkiaSharp;

namespace ErsatzTV.Infrastructure.Tests.Streaming;

[TestFixture]
public class CustomPageRendererTests
{
    private IConfigElementRepository _configElementRepository;
    private ILogger<CustomPageRenderer> _logger;
    private CustomPageRenderer _renderer;
    private string _testCacheFolder;

    [SetUp]
    public void SetUp()
    {
        _configElementRepository = Substitute.For<IConfigElementRepository>();
        _logger = Substitute.For<ILogger<CustomPageRenderer>>();

        _testCacheFolder = Path.Combine(Path.GetTempPath(), "hmcast_cpr_tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_testCacheFolder);

        // Apontar cache temporário de teste
        _renderer = new CustomPageRenderer(_configElementRepository, _logger);
    }

    [TearDown]
    public async Task TearDown()
    {
        if (_renderer != null)
        {
            await _renderer.DisposeAsync();
        }

        if (Directory.Exists(_testCacheFolder))
        {
            try { Directory.Delete(_testCacheFolder, true); } catch { }
        }
    }

    private string FindFFmpegExecutable()
    {
        string[] candidates =
        {
            @"C:\Users\Bros\Videos\ffmpeg.exe",
            @"C:\Program Files\DownloadHelper CoApp\ffmpeg.exe",
            @"C:\Program Files\FormatFactory5.22.0.0\ffmpeg.exe",
            "/usr/bin/ffmpeg"
        };

        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return "ffmpeg";
    }

    [Test]
    public async Task RenderAsync_StaticHtml_Should_Generate_Transparent_Png_With_Correct_Dimensions_And_Alpha()
    {
        var request = new CustomPageRenderRequest(
            HtmlContent: "<div id='box'></div>",
            CssContent: "#box { width: 100px; height: 100px; background-color: rgba(255, 0, 0, 1.0); }",
            AnimationDurationSeconds: null,
            AnimationFps: 30,
            Width: 400,
            Height: 300);

        CustomPageRenderResult result = await _renderer.RenderAsync(request);

        result.Status.ShouldBe(CustomPageRenderStatus.Ready);
        result.IsVideo.ShouldBeFalse();
        File.Exists(result.ContentPath).ShouldBeTrue();

        using (var bitmap = SKBitmap.Decode(result.ContentPath))
        {
            bitmap.Width.ShouldBe(400);
            bitmap.Height.ShouldBe(300);

            // Dentro da caixa (x=50, y=50): vermelho opaco (A=255, R=255, G=0, B=0)
            SKColor inside = bitmap.GetPixel(50, 50);
            TestContext.Out.WriteLine($"Static PNG Inside Box: A={inside.Alpha} R={inside.Red} G={inside.Green} B={inside.Blue}");
            inside.Alpha.ShouldBe((byte)255);
            inside.Red.ShouldBe((byte)255);

            // Fora da caixa (x=300, y=200): transparente (A=0)
            SKColor outside = bitmap.GetPixel(300, 200);
            TestContext.Out.WriteLine($"Static PNG Outside Box: A={outside.Alpha} R={outside.Red} G={outside.Green} B={outside.Blue}");
            outside.Alpha.ShouldBe((byte)0);
        }
    }

    [Test]
    public async Task RenderAsync_EmbeddedScript_Should_Not_Be_Executed()
    {
        // Script tenta alterar a cor do box para vermelho. Como JS da página é desativado, deve permanecer azul.
        var request = new CustomPageRenderRequest(
            HtmlContent: @"
                <div id='box'></div>
                <script>
                    document.getElementById('box').style.backgroundColor = 'rgb(255, 0, 0)';
                </script>",
            CssContent: "#box { width: 100px; height: 100px; background-color: rgb(0, 0, 255); }",
            AnimationDurationSeconds: null,
            AnimationFps: 30,
            Width: 300,
            Height: 200);

        CustomPageRenderResult result = await _renderer.RenderAsync(request);

        result.Status.ShouldBe(CustomPageRenderStatus.Ready);
        File.Exists(result.ContentPath).ShouldBeTrue();

        using (var bitmap = SKBitmap.Decode(result.ContentPath))
        {
            SKColor color = bitmap.GetPixel(50, 50);
            TestContext.Out.WriteLine($"Color with embedded script: A={color.Alpha} R={color.Red} G={color.Green} B={color.Blue}");

            // Cor deve ser azul (R=0, B=255) comprovando que o script NÃO foi executado
            color.Red.ShouldBe((byte)0);
            color.Blue.ShouldBe((byte)255);
        }
    }

    [Test]
    public async Task RenderAsync_Second_Request_Same_Content_Should_Come_From_Cache()
    {
        var request = new CustomPageRenderRequest(
            HtmlContent: "<div class='banner'>Cache Test</div>",
            CssContent: ".banner { color: white; background: rgba(0, 128, 0, 1.0); }",
            AnimationDurationSeconds: null,
            AnimationFps: 30,
            Width: 200,
            Height: 100);

        // Primeiro pedido: renderiza
        CustomPageRenderResult firstResult = await _renderer.RenderAsync(request);
        firstResult.Status.ShouldBe(CustomPageRenderStatus.Ready);
        DateTime firstWriteTime = File.GetLastWriteTimeUtc(firstResult.ContentPath);

        // Segundo pedido: deve vir imediatamente do cache sem alterar o arquivo
        CustomPageRenderResult secondResult = await _renderer.RenderAsync(request);
        secondResult.Status.ShouldBe(CustomPageRenderStatus.Ready);
        secondResult.ContentPath.ShouldBe(firstResult.ContentPath);
        secondResult.Hash.ShouldBe(firstResult.Hash);

        DateTime secondWriteTime = File.GetLastWriteTimeUtc(secondResult.ContentPath);
        secondWriteTime.ShouldBe(firstWriteTime);
    }

    [Test]
    public async Task RenderAsync_CssAnimation_Should_Generate_60_Distinct_Frames_And_Mov_With_Alpha_Surviving_FFmpeg_Decode()
    {
        var request = new CustomPageRenderRequest(
            HtmlContent: "<div id='movingBox'></div>",
            CssContent: @"
                @keyframes slide {
                    0% { transform: translateX(0px); }
                    100% { transform: translateX(200px); }
                }
                #movingBox {
                    width: 50px;
                    height: 50px;
                    background-color: rgba(255, 0, 0, 1.0);
                    animation: slide 2s linear infinite;
                }",
            AnimationDurationSeconds: 2,
            AnimationFps: 30,
            Width: 300,
            Height: 200);

        CustomPageRenderResult result = await _renderer.RenderAsync(request);

        result.Status.ShouldBe(CustomPageRenderStatus.Ready);
        result.IsVideo.ShouldBeTrue();
        result.ContentPath.EndsWith(".mov", StringComparison.OrdinalIgnoreCase).ShouldBeTrue();
        File.Exists(result.ContentPath).ShouldBeTrue();

        var fileInfo = new FileInfo(result.ContentPath);
        TestContext.Out.WriteLine($"Generated MOV: {result.ContentPath} ({fileInfo.Length} bytes)");
        fileInfo.Length.ShouldBeGreaterThan(0);

        // Decodificar o MOV com FFmpeg e verificar sobrevivência do alfa e avanço no tempo
        string ffmpegPath = FindFFmpegExecutable();
        string decodeDir = Path.Combine(Path.GetTempPath(), "hmcast_dec_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(decodeDir);

        try
        {
            await Cli.Wrap(ffmpegPath)
                .WithArguments(new[]
                {
                    "-y",
                    "-i", result.ContentPath,
                    "-pix_fmt", "rgba",
                    Path.Combine(decodeDir, "frame_%04d.png")
                })
                .WithValidation(CommandResultValidation.ZeroExitCode)
                .ExecuteAsync();

            string[] decodedFrames = Directory.GetFiles(decodeDir, "frame_*.png");
            decodedFrames.Length.ShouldBe(60, "Devem ser decodificados exatamente 60 quadros para 2s a 30fps");

            // Quadro 1 (t=0): caixa em x=0..50
            using (var bmp1 = SKBitmap.Decode(decodedFrames[0]))
            {
                SKColor inside = bmp1.GetPixel(25, 25);
                SKColor outside = bmp1.GetPixel(200, 150);

                TestContext.Out.WriteLine($"Decoded Frame 1: inside A={inside.Alpha} R={inside.Red}; outside A={outside.Alpha}");
                inside.Alpha.ShouldBe((byte)255);
                inside.Red.ShouldBe((byte)255);
                outside.Alpha.ShouldBe((byte)0, "Fundo transparente deve sobreviver à decodificação do FFmpeg!");
            }

            // Quadro 60 (t=1.96s): caixa avançou para ~x=196; posição inicial (25,25) agora é transparente
            using (var bmp60 = SKBitmap.Decode(decodedFrames[59]))
            {
                SKColor oldPos = bmp60.GetPixel(25, 25);
                TestContext.Out.WriteLine($"Decoded Frame 60 at (25,25): A={oldPos.Alpha} R={oldPos.Red}");
                oldPos.Alpha.ShouldBe((byte)0, "A caixa avançou no tempo, logo a posição inicial ficou transparente!");

                // O primeiro e o último quadros diferem
                byte[] bytes1 = await File.ReadAllBytesAsync(decodedFrames[0]);
                byte[] bytes60 = await File.ReadAllBytesAsync(decodedFrames[59]);
                bytes1.SequenceEqual(bytes60).ShouldBeFalse("Primeiro e último quadros devem diferir comprovando avanço no tempo");
            }
        }
        finally
        {
            if (Directory.Exists(decodeDir))
            {
                try { Directory.Delete(decodeDir, true); } catch { }
            }
        }
    }
}
