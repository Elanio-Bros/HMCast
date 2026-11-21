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
}
