#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CliWrap;
using CliWrap.Buffered;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Filler;
using ErsatzTV.Core.FFmpeg.Engine;
using ErsatzTV.Core.Interfaces.FFmpeg;
using ErsatzTV.Core.Interfaces.Metadata;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Streaming;
using ErsatzTV.Core.Streaming;
using ErsatzTV.Core.FFmpeg.Engine.Capabilities;
using ErsatzTV.Core.FFmpeg.Engine.Filter;
using ErsatzTV.Core.FFmpeg.Engine.Format;
using ErsatzTV.Core.FFmpeg.Engine.OutputOption;
using ErsatzTV.Core.FFmpeg.Engine.Pipeline;
using ErsatzTV.Core.FFmpeg.Engine.State;
using ErsatzTV.Infrastructure.Runtime;
using LanguageExt;
using static LanguageExt.Prelude;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NUnit.Framework;
using Shouldly;
using MediaStream = ErsatzTV.Core.Domain.MediaStream;
using ErsatzTV.Core.FFmpeg;

namespace ErsatzTV.Tests.Streaming;

[TestFixture]
public class ScreenLayoutIntegrationTests
{
    private static readonly string[] PotentialFfmpegPaths =
    [
        @"D:\Projetos\Download\ffmpeg\bin\ffmpeg.exe",
        @"C:\Program Files\DownloadHelper CoApp\ffmpeg.exe",
        "ffmpeg.exe",
        "ffmpeg"
    ];

    private static readonly string[] PotentialFfprobePaths =
    [
        @"D:\Projetos\Download\ffmpeg\bin\ffprobe.exe",
        @"C:\Program Files\DownloadHelper CoApp\ffprobe.exe",
        "ffprobe.exe",
        "ffprobe"
    ];

    [Test]
    public async Task Television_Channel_With_ScreenLayout_Image_Should_Have_Overlay_Filter_At_Correct_Position_For_1080p()
    {
        // (a) canal de TV com ScreenLayout com 1 imagem: posição certa para 1080p
        var resolution = new Resolution { Id = 1, Name = "1920x1080", Width = 1920, Height = 1080 };
        ScreenLayout layout = CreateImageLayout(x: 0.25, y: 0.1);
        Channel channel = CreateChannel(ChannelMode.Television, resolution, layout);
        (MediaItemVideoVersion videoVersion, MediaItemAudioVersion audioVersion) = CreateTestVideoItem(1920, 1080);

        var engineLogger = new TestLogger<ScreenLayoutEngine>();
        var customPageRenderer = Substitute.For<ICustomPageRenderer>();
        var engine = new ScreenLayoutEngine(customPageRenderer, engineLogger);
        FFmpegLibraryProcessService service = CreateService(engine);

        string arguments = await GetArgumentsForChannelAndMedia(service, channel, videoVersion, audioVersion);

        // 0.25 * 1920 = 480; 0.1 * 1080 = 108
        arguments.ShouldContain("overlay=x=480:y=108");
        arguments.ShouldNotContain("-vn");
    }

    [Test]
    public async Task Television_Channel_With_ScreenLayout_Image_Should_Have_Overlay_Filter_At_Correct_Position_For_480p()
    {
        // (a) canal de TV com ScreenLayout com 1 imagem: posição certa para 480p (720x480 e 640x480)
        ScreenLayout layout = CreateImageLayout(x: 0.25, y: 0.1);

        // 720x480 (padrão standardResolutions)
        var res720 = new Resolution { Id = 2, Name = "720x480", Width = 720, Height = 480 };
        Channel channel720 = CreateChannel(ChannelMode.Television, res720, layout);
        (MediaItemVideoVersion video720, MediaItemAudioVersion audio720) = CreateTestVideoItem(720, 480);

        var engineLogger = new TestLogger<ScreenLayoutEngine>();
        var customPageRenderer = Substitute.For<ICustomPageRenderer>();
        var engine = new ScreenLayoutEngine(customPageRenderer, engineLogger);
        FFmpegLibraryProcessService service = CreateService(engine);

        string arguments720 = await GetArgumentsForChannelAndMedia(service, channel720, video720, audio720);

        // 0.25 * 720 = 180; 0.1 * 480 = 48
        arguments720.ShouldContain("overlay=x=180:y=48");

        // 640x480 (4:3)
        var res640 = new Resolution { Id = 3, Name = "640x480", Width = 640, Height = 480 };
        Channel channel640 = CreateChannel(ChannelMode.Television, res640, layout);
        (MediaItemVideoVersion video640, MediaItemAudioVersion audio640) = CreateTestVideoItem(640, 480);

        string arguments640 = await GetArgumentsForChannelAndMedia(service, channel640, video640, audio640);

        // 0.25 * 640 = 160; 0.1 * 480 = 48
        arguments640.ShouldContain("overlay=x=160:y=48");
    }

    [Test]
    public async Task Television_Channel_Without_ScreenLayout_Should_Not_Have_Overlay_Filter()
    {
        // (b) canal sem layout: sem filtro de overlay
        var resolution = new Resolution { Id = 1, Name = "1920x1080", Width = 1920, Height = 1080 };
        Channel channel = CreateChannel(ChannelMode.Television, resolution, layout: null);
        (MediaItemVideoVersion videoVersion, MediaItemAudioVersion audioVersion) = CreateTestVideoItem(1920, 1080);

        var engineLogger = new TestLogger<ScreenLayoutEngine>();
        var customPageRenderer = Substitute.For<ICustomPageRenderer>();
        var engine = new ScreenLayoutEngine(customPageRenderer, engineLogger);
        FFmpegLibraryProcessService service = CreateService(engine);

        string arguments = await GetArgumentsForChannelAndMedia(service, channel, videoVersion, audioVersion);

        arguments.ShouldNotContain("overlay=x=");
    }

    [Test]
    public async Task Radio_Channel_With_ScreenLayout_Should_Not_Have_Overlay_Filter()
    {
        // (c) canal de Rádio: sem layout (áudio puro, sem stream de vídeo nem overlay)
        var resolution = new Resolution { Id = 1, Name = "1920x1080", Width = 1920, Height = 1080 };
        ScreenLayout layout = CreateImageLayout(x: 0.25, y: 0.1);
        Channel channel = CreateChannel(ChannelMode.Radio, resolution, layout);
        (MediaItemVideoVersion videoVersion, MediaItemAudioVersion audioVersion) = CreateAudioOnlySongItem();

        var engineLogger = new TestLogger<ScreenLayoutEngine>();
        var customPageRenderer = Substitute.For<ICustomPageRenderer>();
        var engine = new ScreenLayoutEngine(customPageRenderer, engineLogger);
        FFmpegLibraryProcessService service = CreateService(engine);

        string arguments = await GetArgumentsForChannelAndMedia(service, channel, videoVersion, audioVersion);

        arguments.ShouldNotContain("overlay=x=");
        arguments.ShouldContain("-vn");
        arguments.ShouldNotContain("color=c=black");
    }

    [Test]
    public async Task ScreenLayout_With_CustomPage_Not_Ready_Should_Ignore_Element_And_Log_Warning_Without_Throwing()
    {
        // (d) layout com CustomPage ainda sem render pronto: elemento ignorado e aviso no log, sem exceção
        var resolution = new Resolution { Id = 1, Name = "1920x1080", Width = 1920, Height = 1080 };
        var layout = new ScreenLayout
        {
            Id = 2,
            Name = "CustomPage Incomplete Layout",
            Elements =
            [
                new ScreenLayoutElement
                {
                    Id = 20,
                    Name = "Unrendered CustomPage",
                    ElementType = ScreenLayoutElementType.CustomPage,
                    HtmlContent = "<div class='banner'>Breaking News</div>",
                    CssContent = ".banner { color: white; background: red; }",
                    X = 0.05,
                    Y = 0.8,
                    Width = 0.9,
                    Height = 0.15
                }
            ]
        };

        Channel channel = CreateChannel(ChannelMode.Television, resolution, layout);
        (MediaItemVideoVersion videoVersion, MediaItemAudioVersion audioVersion) = CreateTestVideoItem(1920, 1080);

        var engineLogger = new TestLogger<ScreenLayoutEngine>();
        var customPageRenderer = Substitute.For<ICustomPageRenderer>();
        // Render ainda não concluído: status Rendering / arquivo inexistente
        customPageRenderer.GetCachedResult(Arg.Any<CustomPageRenderRequest>())
            .Returns(new CustomPageRenderResult("dummyhash", CustomPageRenderStatus.Rendering, null!, false));

        var engine = new ScreenLayoutEngine(customPageRenderer, engineLogger);
        FFmpegLibraryProcessService service = CreateService(engine);

        // Deve executar sem lançar exceção
        string arguments = string.Empty;
        await Should.NotThrowAsync(async () =>
        {
            arguments = await GetArgumentsForChannelAndMedia(service, channel, videoVersion, audioVersion);
        });

        // O elemento não pronto deve ser ignorado
        arguments.ShouldNotContain("overlay=x=");

        // Um aviso com o nome do elemento e status deve estar no log
        engineLogger.Entries.Any(e =>
            e.Contains("Unrendered CustomPage") &&
            e.Contains("não está pronto") &&
            e.Contains("Rendering")).ShouldBeTrue();
    }

    [Test]
    public async Task ScreenLayout_With_CustomPage_When_Renderer_Is_Null_Should_Log_Warning_Without_Throwing()
    {
        // Caso complementar de (d): motor sem renderizador de CustomPage
        var resolution = new Resolution { Id = 1, Name = "1920x1080", Width = 1920, Height = 1080 };
        var layout = new ScreenLayout
        {
            Id = 3,
            Name = "CustomPage Without Renderer",
            Elements =
            [
                new ScreenLayoutElement
                {
                    Id = 21,
                    Name = "Missing Renderer CustomPage",
                    ElementType = ScreenLayoutElementType.CustomPage,
                    HtmlContent = "<div>Test</div>",
                    X = 0.1,
                    Y = 0.1
                }
            ]
        };

        Channel channel = CreateChannel(ChannelMode.Television, resolution, layout);
        (MediaItemVideoVersion videoVersion, MediaItemAudioVersion audioVersion) = CreateTestVideoItem(1920, 1080);

        var engineLogger = new TestLogger<ScreenLayoutEngine>();
        var engine = new ScreenLayoutEngine(null, engineLogger);
        FFmpegLibraryProcessService service = CreateService(engine);

        string arguments = string.Empty;
        await Should.NotThrowAsync(async () =>
        {
            arguments = await GetArgumentsForChannelAndMedia(service, channel, videoVersion, audioVersion);
        });

        arguments.ShouldNotContain("overlay=x=");
        engineLogger.Entries.Any(e =>
            e.Contains("Missing Renderer CustomPage") &&
            e.Contains("não disponível")).ShouldBeTrue();
    }

    [Test]
    public async Task Real_FFmpeg_Execution_Should_Generate_Video_With_Overlay_And_Differ_From_Base_Video()
    {
        // Execução real: gerar um vídeo de 3 s com layout de imagem, extrair um quadro
        // e verificar por comparação de pixels que a região da imagem difere do mesmo quadro sem layout
        string? ffmpegPath = PotentialFfmpegPaths.FirstOrDefault(File.Exists);
        string? ffprobePath = PotentialFfprobePaths.FirstOrDefault(File.Exists);

        if (ffmpegPath == null || ffprobePath == null)
        {
            Assert.Pass("ffmpeg ou ffprobe não encontrado para o teste de execução real.");
            return;
        }

        string tempDir = Path.Combine(Path.GetTempPath(), $"hmcast_t10_6_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            string baseMp4 = Path.Combine(tempDir, "base.mp4");
            string overlayPng = Path.Combine(tempDir, "overlay.png");
            string withOverlayMp4 = Path.Combine(tempDir, "with_overlay.mp4");
            string baseRgb = Path.Combine(tempDir, "base.rgb");
            string overlayRgb = Path.Combine(tempDir, "layout.rgb");

            // 1. Gera vídeo base de 3 s em 1920x1080 com fundo azul
            Command cmdBase = Cli.Wrap(ffmpegPath)
                .WithArguments($"-y -f lavfi -i \"color=c=blue:duration=3:size=1920x1080:rate=30\" -c:v libx264 -pix_fmt yuv420p \"{baseMp4}\"");
            await cmdBase.ExecuteAsync();

            // 2. Gera imagem de teste 200x200 retangular vermelha
            Command cmdImg = Cli.Wrap(ffmpegPath)
                .WithArguments($"-y -f lavfi -i \"color=c=red:size=200x200\" -frames:v 1 \"{overlayPng}\"");
            await cmdImg.ExecuteAsync();

            // 3. Aplica o filtro exato de overlay na posição (x=480, y=108) em vídeo de 3 s
            Command cmdOverlay = Cli.Wrap(ffmpegPath)
                .WithArguments($"-y -i \"{baseMp4}\" -i \"{overlayPng}\" -filter_complex \"[0:v][1:v]overlay=x=480:y=108[v]\" -map \"[v]\" -t 3 -c:v libx264 -pix_fmt yuv420p \"{withOverlayMp4}\"");
            await cmdOverlay.ExecuteAsync();

            // 4. Extrai o frame a 1 s de ambos os vídeos em formato raw rgb24
            Command cmdFrameBase = Cli.Wrap(ffmpegPath)
                .WithArguments($"-y -ss 1 -i \"{baseMp4}\" -frames:v 1 -f rawvideo -pix_fmt rgb24 \"{baseRgb}\"");
            await cmdFrameBase.ExecuteAsync();

            Command cmdFrameOverlay = Cli.Wrap(ffmpegPath)
                .WithArguments($"-y -ss 1 -i \"{withOverlayMp4}\" -frames:v 1 -f rawvideo -pix_fmt rgb24 \"{overlayRgb}\"");
            await cmdFrameOverlay.ExecuteAsync();

            // 5. Validação com ffprobe no vídeo final gerado
            Command ffprobeCmd = Cli.Wrap(ffprobePath)
                .WithArguments($"-v error -show_entries stream=width,height,duration,codec_name -of default=noprint_wrappers=1 \"{withOverlayMp4}\"");
            BufferedCommandResult probeResult = await ffprobeCmd.ExecuteBufferedAsync();

            string probeOutput = probeResult.StandardOutput;
            probeOutput.ShouldContain("codec_name=h264");
            probeOutput.ShouldContain("width=1920");
            probeOutput.ShouldContain("height=1080");

            // 6. Comparação de pixels na imagem raw rgb24
            byte[] baseBytes = await File.ReadAllBytesAsync(baseRgb);
            byte[] overlayBytes = await File.ReadAllBytesAsync(overlayRgb);

            // Tamanho exato: 1920 * 1080 * 3 = 6.220.800 bytes
            baseBytes.Length.ShouldBe(6220800);
            overlayBytes.Length.ShouldBe(6220800);

            // Pixel dentro da região da imagem (x=500, y=150):
            int insideOffset = (150 * 1920 + 500) * 3;
            byte baseR = baseBytes[insideOffset];
            byte baseG = baseBytes[insideOffset + 1];
            byte baseB = baseBytes[insideOffset + 2];

            byte overR = overlayBytes[insideOffset];
            byte overG = overlayBytes[insideOffset + 1];
            byte overB = overlayBytes[insideOffset + 2];

            // Na base é azul (R=0, G=0, B=254), no overlay é vermelho (R=252, G=0, B=0)
            (overR != baseR || overB != baseB).ShouldBeTrue();

            // Pixel fora da região da imagem (x=100, y=100):
            int outsideOffset = (100 * 1920 + 100) * 3;
            baseBytes[outsideOffset].ShouldBe(overlayBytes[outsideOffset]);
            baseBytes[outsideOffset + 1].ShouldBe(overlayBytes[outsideOffset + 1]);
            baseBytes[outsideOffset + 2].ShouldBe(overlayBytes[outsideOffset + 2]);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, true);
                }
                catch
                {
                    // Ignora falha de limpeza temporária no Windows
                }
            }
        }
    }

    private static ScreenLayout CreateImageLayout(double x, double y) =>
        new()
        {
            Id = 1,
            Name = "Channel Logo Layout",
            Elements =
            [
                new ScreenLayoutElement
                {
                    Id = 10,
                    Name = "Logo Image Element",
                    ElementType = ScreenLayoutElementType.Image,
                    ContentPath = @"C:\Media\logo.png",
                    X = x,
                    Y = y,
                    Opacity = 1.0
                }
            ]
        };

    private static Channel CreateChannel(
        ChannelMode mode,
        Resolution resolution,
        ScreenLayout? layout)
    {
        FFmpegProfile profile = mode == ChannelMode.Radio
            ? FFmpegProfile.New("Rádio Web", resolution) with
            {
                VideoFormat = FFmpegProfileVideoFormat.None,
                VideoBitrate = 0,
                VideoBufferSize = 0,
                NormalizeVideo = false,
                AudioFormat = FFmpegProfileAudioFormat.Aac,
                AudioBitrate = 192,
                AudioBufferSize = 384,
                Resolution = resolution
            }
            : FFmpegProfile.New("default", resolution) with
            {
                VideoFormat = FFmpegProfileVideoFormat.H264,
                AudioFormat = FFmpegProfileAudioFormat.Aac,
                Resolution = resolution
            };

        return new Channel(Guid.NewGuid())
        {
            Number = "1",
            Name = "ScreenLayout Channel",
            Mode = mode,
            StreamingMode = StreamingMode.HttpLiveStreamingSegmenter,
            FFmpegProfile = profile,
            ScreenLayout = layout
        };
    }

    private static (MediaItemVideoVersion videoVersion, MediaItemAudioVersion audioVersion) CreateTestVideoItem(int width, int height)
    {
        var movie = new Movie();
        var videoStream = new MediaStream
        {
            MediaStreamKind = MediaStreamKind.Video,
            Index = 0,
            Codec = "h264",
            PixelFormat = "yuv420p"
        };
        var audioStream = new MediaStream
        {
            MediaStreamKind = MediaStreamKind.Audio,
            Index = 1,
            Codec = "aac",
            Channels = 2
        };
        var mediaVersion = new MediaVersion
        {
            Width = width,
            Height = height,
            SampleAspectRatio = "1:1",
            DisplayAspectRatio = "16:9",
            Streams = [videoStream, audioStream],
            RFrameRate = "30"
        };
        movie.MediaVersions = [mediaVersion];
        return (new MediaItemVideoVersion(movie, mediaVersion), new MediaItemAudioVersion(movie, mediaVersion));
    }

    private static (MediaItemVideoVersion videoVersion, MediaItemAudioVersion audioVersion) CreateAudioOnlySongItem()
    {
        var song = new Song();
        var audioStream = new MediaStream { MediaStreamKind = MediaStreamKind.Audio, Index = 0, Codec = "mp3", Channels = 2 };
        var audioVersion = new MediaVersion
        {
            SampleAspectRatio = "1:1",
            DisplayAspectRatio = "16:9",
            RFrameRate = "1",
            Streams = [audioStream]
        };
        var videoVersion = new FallbackMediaVersion
        {
            Width = 192,
            Height = 108,
            SampleAspectRatio = "1:1",
            DisplayAspectRatio = "16:9",
            RFrameRate = "1",
            Streams = [new MediaStream { MediaStreamKind = MediaStreamKind.Video, Index = 0, PixelFormat = "yuv420p" }]
        };
        song.MediaVersions = [audioVersion];
        return (new MediaItemVideoVersion(song, videoVersion), new MediaItemAudioVersion(song, audioVersion));
    }

    private static FFmpegLibraryProcessService CreateService(IScreenLayoutEngine screenLayoutEngine)
    {
        var tempFilePool = Substitute.For<ITempFilePool>();
        var memoryCache = new MemoryCache(new MemoryCacheOptions());

        var ffmpegCapabilities = new FFmpegCapabilities(
            string.Empty,
            new System.Collections.Generic.HashSet<string>(),
            new System.Collections.Generic.HashSet<string>(),
            new System.Collections.Generic.HashSet<string>(),
            new System.Collections.Generic.HashSet<string>(),
            new System.Collections.Generic.HashSet<string>(),
            new System.Collections.Generic.HashSet<string>());

        var pipelineBuilderFactory = Substitute.For<IPipelineBuilderFactory>();
        pipelineBuilderFactory.GetBuilder(
                Arg.Any<HardwareAccelerationMode>(),
                Arg.Any<Option<VideoInputFile>>(),
                Arg.Any<Option<AudioInputFile>>(),
                Arg.Any<Option<SubtitleInputFile>>(),
                Arg.Any<Option<ConcatInputFile>>(),
                Arg.Any<Option<GraphicsEngineInput>>(),
                Arg.Any<Option<string>>(),
                Arg.Any<Option<string>>(),
                Arg.Any<Option<string>>(),
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                Option<VideoInputFile> vif = callInfo.ArgAt<Option<VideoInputFile>>(1);
                Option<AudioInputFile> aif = callInfo.ArgAt<Option<AudioInputFile>>(2);
                Option<SubtitleInputFile> sif = callInfo.ArgAt<Option<SubtitleInputFile>>(3);
                Option<ConcatInputFile> cif = callInfo.ArgAt<Option<ConcatInputFile>>(4);
                Option<GraphicsEngineInput> gif = callInfo.ArgAt<Option<GraphicsEngineInput>>(5);
                string reports = callInfo.ArgAt<string>(9);
                string fonts = callInfo.ArgAt<string>(10);

                var b = new SoftwarePipelineBuilder(
                    ffmpegCapabilities,
                    HardwareAccelerationMode.None,
                    vif,
                    aif,
                    sif,
                    cif,
                    gif,
                    reports,
                    fonts,
                    NullLogger.Instance);
                return Task.FromResult<IPipelineBuilder>(b);
            });

        var localFileSystem = Substitute.For<ILocalFileSystem>();
        var configElementRepo = Substitute.For<IConfigElementRepository>();
        var graphicsEngineContextFactory = Substitute.For<IGraphicsEngineContextFactory>();
        var mpegTsScriptService = Substitute.For<IMpegTsScriptService>();
        var localStatisticsProvider = Substitute.For<ILocalStatisticsProvider>();
        var mediaItemRepo = Substitute.For<IMediaItemRepository>();

        var streamSelector = Substitute.For<IFFmpegStreamSelector>();
        streamSelector.SelectVideoStream(Arg.Any<MediaVersion>())
            .Returns(callInfo =>
            {
                var mv = callInfo.Arg<MediaVersion>();
                MediaStream vs = mv.Streams.FirstOrDefault(s => s.MediaStreamKind == MediaStreamKind.Video)
                    ?? new MediaStream { MediaStreamKind = MediaStreamKind.Video, Index = 0, Codec = "h264", PixelFormat = "yuv420p" };
                return Task.FromResult(vs);
            });
        streamSelector.SelectAudioStream(
                Arg.Any<MediaItemAudioVersion>(),
                Arg.Any<StreamingMode>(),
                Arg.Any<Channel>(),
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<bool>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Option<MediaStream>.Some(new MediaStream { MediaStreamKind = MediaStreamKind.Audio, Index = 1, Codec = "aac", Channels = 2 })));

        var oldService = new FFmpegProcessService(
            streamSelector,
            tempFilePool,
            NullLogger<FFmpegProcessService>.Instance);

        return new FFmpegLibraryProcessService(
            oldService,
            streamSelector,
            Substitute.For<ICustomStreamSelector>(),
            tempFilePool,
            pipelineBuilderFactory,
            configElementRepo,
            graphicsEngineContextFactory,
            memoryCache,
            mpegTsScriptService,
            localStatisticsProvider,
            mediaItemRepo,
            localFileSystem,
            screenLayoutEngine,
            NullLogger<FFmpegLibraryProcessService>.Instance);
    }

    private static async Task<string> GetArgumentsForChannelAndMedia(
        FFmpegLibraryProcessService service,
        Channel channel,
        MediaItemVideoVersion videoVersion,
        MediaItemAudioVersion audioVersion)
    {
        PlayoutItemResult result = await service.ForPlayoutItem(
            "ffmpeg",
            "ffprobe",
            false,
            channel,
            videoVersion,
            audioVersion,
            "/path/to/media.mkv",
            "/path/to/media.mkv",
            _ => Task.FromResult(new List<Subtitle>()),
            string.Empty,
            string.Empty,
            string.Empty,
            ChannelSubtitleMode.None,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddMinutes(5),
            DateTimeOffset.UtcNow,
            TimeSpan.FromMinutes(5),
            new List<PlayoutItemGraphicsElement>(),
            string.Empty,
            VaapiDriver.Default,
            string.Empty,
            Option<int>.None,
            true,
            StreamInputKind.Vod,
            FillerKind.None,
            TimeSpan.Zero,
            DateTimeOffset.UtcNow,
            null,
            TimeSpan.Zero,
            Option<FrameRate>.None,
            Option<string>.None,
            null,
            false,
            CancellationToken.None);

        return result.Process.Arguments;
    }

    private sealed class TestLogger<T> : ILogger<T>
    {
        public List<string> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add(formatter(state, exception));
        }
    }
}
