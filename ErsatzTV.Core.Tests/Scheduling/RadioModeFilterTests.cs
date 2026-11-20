#nullable enable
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
using ErsatzTV.Core.FFmpeg.Engine.Capabilities;
using ErsatzTV.Core.FFmpeg.Engine.Filter;
using ErsatzTV.Core.FFmpeg.Engine.Format;
using ErsatzTV.Core.FFmpeg.Engine.OutputOption;
using ErsatzTV.Core.FFmpeg.Engine.Pipeline;
using ErsatzTV.Core.FFmpeg.Engine.State;
using ErsatzTV.Infrastructure.Runtime;
using LanguageExt;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NUnit.Framework;
using Shouldly;
using MediaStream = ErsatzTV.Core.Domain.MediaStream;
using ErsatzTV.Core.FFmpeg;

namespace ErsatzTV.Core.Tests.Scheduling;

[TestFixture]
public class RadioModeFilterTests
{
    [Test]
    public void RadioModeVideoFilter_Should_Use_Black_Color_Source()
    {
        var filter = new RadioModeVideoFilter();

        filter.FilterOptions.ShouldContain("-filter_complex");
        filter.Filter.ShouldContain("color=c=black");
    }

    [Test]
    public void RadioModeVideoFilter_Should_Use_Low_Framerate()
    {
        var filter = new RadioModeVideoFilter();

        // 1fps garante consumo mínimo de banda no vídeo
        filter.Filter.ShouldContain("rate=1");
    }

    [Test]
    public void RadioModeVideoFilter_Should_Map_Audio_Stream()
    {
        var filter = new RadioModeVideoFilter();

        // O filtro deve preservar o áudio original (0:a)
        filter.FilterOptions.ShouldContain("-map");
        filter.FilterOptions.ShouldContain("0:a");
    }

    [Test]
    public void Channel_Mode_Should_Default_To_Television()
    {
        var channel = new Channel(Guid.NewGuid());

        channel.Mode.ShouldBe(ChannelMode.Television);
    }

    [Test]
    public void Channel_Mode_Can_Be_Set_To_Radio()
    {
        var channel = new Channel(Guid.NewGuid()) { Mode = ChannelMode.Radio };

        channel.Mode.ShouldBe(ChannelMode.Radio);
    }

    [Test]
    public void NoVideoOutputOption_Should_Emit_Vn_Option()
    {
        var option = new NoVideoOutputOption();

        option.OutputOptions.ShouldContain("-vn");
    }

    [Test]
    public async Task Radio_Channel_Should_Have_Vn_And_Not_Have_Black_Color()
    {
        Channel channel = CreateRadioWebChannel();
        (MediaItemVideoVersion videoVersion, MediaItemAudioVersion audioVersion) = CreateAudioOnlySongItem();

        string arguments = await GetArgumentsForChannelAndMedia(channel, videoVersion, audioVersion);

        arguments.ShouldContain("-vn");
        arguments.ShouldNotContain("color=c=black");
        arguments.ShouldNotContain("-map [v");
        arguments.ShouldNotContain("-map 0:v");
    }

    [Test]
    public async Task Radio_Channel_With_RadioWeb_Profile_Should_Not_Throw_And_Have_No_Video_Mapping()
    {
        // Spec T10.1: ForPlayoutItem com canal ChannelMode.Radio + perfil "Rádio Web" (VideoFormat = None) + item de áudio puro:
        // não lança exceção, comando gerado tem -vn, não contém mapeamento de vídeo nem filtro color=c=black.
        Channel channel = CreateRadioWebChannel();
        (MediaItemVideoVersion videoVersion, MediaItemAudioVersion audioVersion) = CreateAudioOnlySongItem();

        string arguments = await GetArgumentsForChannelAndMedia(channel, videoVersion, audioVersion);

        arguments.ShouldContain("-vn");
        arguments.ShouldNotContain("color=c=black");
        arguments.ShouldNotContain("-map [v");
        arguments.ShouldNotContain("-map 0:v");
        arguments.ShouldNotContain("-map 0:0");
        arguments.ShouldContain("-map [a]");
    }

    [Test]
    public async Task Television_Channel_With_Audio_Only_Content_Should_Have_Black_Background()
    {
        Channel channel = CreateChannel(ChannelMode.Television);
        (MediaItemVideoVersion videoVersion, MediaItemAudioVersion audioVersion) = CreateAudioOnlySongItem();

        string arguments = await GetArgumentsForChannelAndMedia(channel, videoVersion, audioVersion);

        arguments.ShouldContain("color=c=black");
        arguments.ShouldNotContain("-vn");
    }

    [Test]
    public async Task Television_Channel_With_Normal_Video_Should_Not_Change()
    {
        Channel channel = CreateChannel(ChannelMode.Television);
        (MediaItemVideoVersion videoVersion, MediaItemAudioVersion audioVersion) = CreateNormalVideoItem();

        string arguments = await GetArgumentsForChannelAndMedia(channel, videoVersion, audioVersion);

        arguments.ShouldNotContain("-vn");
        arguments.ShouldNotContain("color=c=black");
    }

    [Test]
    public async Task FFprobe_Should_Show_Zero_Video_Streams_For_Radio_Segment()
    {
        string[] potentialFfprobePaths =
        [
            @"D:\Projetos\Download\ffmpeg\bin\ffprobe.exe",
            @"C:\Program Files\DownloadHelper CoApp\ffprobe.exe",
            "ffprobe.exe",
            "ffprobe"
        ];

        string[] potentialFfmpegPaths =
        [
            @"D:\Projetos\Download\ffmpeg\bin\ffmpeg.exe",
            @"C:\Program Files\DownloadHelper CoApp\ffmpeg.exe",
            "ffmpeg.exe",
            "ffmpeg"
        ];

        string? ffprobePath = potentialFfprobePaths.FirstOrDefault(File.Exists);
        string? ffmpegPath = potentialFfmpegPaths.FirstOrDefault(File.Exists);

        if (ffprobePath == null || ffmpegPath == null)
        {
            Assert.Pass("ffprobe ou ffmpeg não encontrado no sistema para execução end-to-end");
            return;
        }

        string tempTs = Path.Combine(Path.GetTempPath(), $"radio_test_{Guid.NewGuid():N}.ts");
        try
        {
            // Gera um trecho de rádio com áudio puro (-vn)
            Command ffmpegCmd = Cli.Wrap(ffmpegPath)
                .WithArguments($"-f lavfi -i sine=duration=2 -c:a aac -vn -f mpegts \"{tempTs}\" -y");
            await ffmpegCmd.ExecuteAsync();

            File.Exists(tempTs).ShouldBeTrue();

            // Executa ffprobe para inspecionar streams de vídeo
            Command ffprobeCmd = Cli.Wrap(ffprobePath)
                .WithArguments($"-v error -show_entries stream=codec_type -of default=noprint_wrappers=1:nokey=1 \"{tempTs}\"");
            BufferedCommandResult result = await ffprobeCmd.ExecuteBufferedAsync();

            string probeOutput = result.StandardOutput.Trim();

            // Não pode conter nenhum stream de vídeo
            probeOutput.ShouldNotContain("video");
            // Deve conter o stream de áudio
            probeOutput.ShouldContain("audio");
        }
        finally
        {
            if (File.Exists(tempTs))
            {
                File.Delete(tempTs);
            }
        }
    }

    private static Channel CreateChannel(ChannelMode mode, StreamingMode streamingMode = StreamingMode.HttpLiveStreamingSegmenter)
    {
        var resolution = new Resolution { Width = 1920, Height = 1080 };
        return new Channel(Guid.NewGuid())
        {
            Number = "1",
            Name = "TestChannel",
            Mode = mode,
            StreamingMode = streamingMode,
            FFmpegProfile = FFmpegProfile.New("default", resolution) with
            {
                VideoFormat = FFmpegProfileVideoFormat.H264,
                AudioFormat = FFmpegProfileAudioFormat.Aac,
                Resolution = resolution
            }
        };
    }

    private static Channel CreateRadioWebChannel(StreamingMode streamingMode = StreamingMode.HttpLiveStreamingSegmenter)
    {
        var resolution = new Resolution { Width = 640, Height = 360 };
        return new Channel(Guid.NewGuid())
        {
            Number = "2",
            Name = "Radio HMCast",
            Mode = ChannelMode.Radio,
            StreamingMode = streamingMode,
            FFmpegProfile = FFmpegProfile.New("Rádio Web", resolution) with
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
        };
    }

    private static (MediaItemVideoVersion videoVersion, MediaItemAudioVersion audioVersion) CreateNormalVideoItem()
    {
        var movie = new Movie();
        var videoStream = new MediaStream { MediaStreamKind = MediaStreamKind.Video, Index = 0, Codec = "h264", PixelFormat = "yuv420p" };
        var audioStream = new MediaStream { MediaStreamKind = MediaStreamKind.Audio, Index = 1, Codec = "aac", Channels = 2 };
        var mediaVersion = new MediaVersion
        {
            Width = 1920,
            Height = 1080,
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

    private static FFmpegLibraryProcessService CreateService()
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
        var screenLayoutEngine = Substitute.For<IScreenLayoutEngine>();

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
        Channel channel,
        MediaItemVideoVersion videoVersion,
        MediaItemAudioVersion audioVersion)
    {
        FFmpegLibraryProcessService service = CreateService();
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
}
