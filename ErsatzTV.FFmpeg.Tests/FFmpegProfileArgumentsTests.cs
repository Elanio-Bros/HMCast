using System;
using System.Collections.Generic;
using ErsatzTV.FFmpeg.Capabilities;
using ErsatzTV.FFmpeg.Encoder;
using ErsatzTV.FFmpeg.Encoder.Nvenc;
using ErsatzTV.FFmpeg.Encoder.Qsv;
using ErsatzTV.FFmpeg.Format;
using ErsatzTV.FFmpeg.OutputFormat;
using ErsatzTV.FFmpeg.OutputOption;
using ErsatzTV.FFmpeg.Pipeline;
using ErsatzTV.FFmpeg.Preset;
using ErsatzTV.FFmpeg.State;
using LanguageExt;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NUnit.Framework;
using Shouldly;
using static LanguageExt.Prelude;

namespace ErsatzTV.FFmpeg.Tests;

[TestFixture]
public class FFmpegProfileArgumentsTests
{
    private readonly ILogger _logger = Substitute.For<ILogger>();

    [Test]
    [TestCase("ultrafast", "ultrafast")]
    [TestCase("superfast", "superfast")]
    [TestCase("veryfast", "veryfast")]
    [TestCase("faster", "faster")]
    [TestCase("fast", "fast")]
    [TestCase("medium", "medium")]
    [TestCase("slow", "slow")]
    public void Libx264_Should_Pass_Preset_Directly(string preset, string expected)
    {
        var encoder = new EncoderLibx264(Option<string>.None, Some(preset));
        encoder.OutputOptions.ShouldContain("-preset:v");
        encoder.OutputOptions.ShouldContain(expected);
    }

    [Test]
    public void Libx264_Should_Not_Contain_Preset_When_Null_Or_Empty()
    {
        var encoderNone = new EncoderLibx264(Option<string>.None, Option<string>.None);
        encoderNone.OutputOptions.ShouldNotContain("-preset:v");

        var encoderEmpty = new EncoderLibx264(Option<string>.None, Some(string.Empty));
        encoderEmpty.OutputOptions.ShouldNotContain("-preset:v");
    }

    [Test]
    [TestCase("ultrafast", "ultrafast")]
    [TestCase("medium", "medium")]
    [TestCase("slow", "slow")]
    public void Libx265_Should_Pass_Preset_Directly(string preset, string expected)
    {
        var currentState = new FrameState(
            false,
            false,
            VideoFormat.Copy,
            Option<string>.None,
            Option<string>.None,
            false,
            Option<IPixelFormat>.None,
            new FrameSize(1920, 1080),
            new FrameSize(1920, 1080),
            Option<FrameSize>.None,
            FFmpegFilterMode.Software,
            false,
            Option<FrameRate>.None,
            Option<int>.None,
            Option<int>.None,
            Option<int>.None,
            false,
            false);

        var encoder = new EncoderLibx265(currentState, Some(preset));
        encoder.OutputOptions.ShouldContain("-preset:v");
        encoder.OutputOptions.ShouldContain(expected);
    }

    [Test]
    public void Libx265_Should_Not_Contain_Preset_When_Null_Or_Empty()
    {
        var currentState = new FrameState(
            false,
            false,
            VideoFormat.Copy,
            Option<string>.None,
            Option<string>.None,
            false,
            Option<IPixelFormat>.None,
            new FrameSize(1920, 1080),
            new FrameSize(1920, 1080),
            Option<FrameSize>.None,
            FFmpegFilterMode.Software,
            false,
            Option<FrameRate>.None,
            Option<int>.None,
            Option<int>.None,
            Option<int>.None,
            false,
            false);

        var encoderNone = new EncoderLibx265(currentState, Option<string>.None);
        encoderNone.OutputOptions.ShouldNotContain("-preset:v");

        var encoderEmpty = new EncoderLibx265(currentState, Some(string.Empty));
        encoderEmpty.OutputOptions.ShouldNotContain("-preset:v");
    }

    [Test]
    [TestCase("ultrafast", "p1")]
    [TestCase("superfast", "p2")]
    [TestCase("veryfast", "p3")]
    [TestCase("faster", "p4")]
    [TestCase("fast", "p5")]
    [TestCase("medium", "p6")]
    [TestCase("slow", "p7")]
    [TestCase("llhp", "llhp")]
    [TestCase("llhq", "llhq")]
    [TestCase("p4", "p4")]
    public void Nvenc_H264_Should_Map_Presets(string preset, string expected)
    {
        var encoder = new EncoderH264Nvenc(Option<string>.None, Some(preset));
        encoder.OutputOptions.ShouldContain("-preset:v");
        encoder.OutputOptions.ShouldContain(expected);
    }

    [Test]
    public void Nvenc_H264_Should_Not_Contain_Preset_When_Null_Or_Empty()
    {
        var encoderNone = new EncoderH264Nvenc(Option<string>.None, Option<string>.None);
        encoderNone.OutputOptions.ShouldNotContain("-preset:v");

        var encoderEmpty = new EncoderH264Nvenc(Option<string>.None, Some(string.Empty));
        encoderEmpty.OutputOptions.ShouldNotContain("-preset:v");
    }

    [Test]
    [TestCase("ultrafast", "p1")]
    [TestCase("superfast", "p2")]
    [TestCase("medium", "p6")]
    [TestCase("slow", "p7")]
    [TestCase("llhp", "llhp")]
    public void Nvenc_Hevc_Should_Map_Presets(string preset, string expected)
    {
        var encoder = new EncoderHevcNvenc(Substitute.For<IHardwareCapabilities>(), Some(preset), 8, false);
        encoder.OutputOptions.ShouldContain("-preset:v");
        encoder.OutputOptions.ShouldContain(expected);
    }

    [Test]
    public void Nvenc_Hevc_Should_Not_Contain_Preset_When_Null_Or_Empty()
    {
        var encoderNone = new EncoderHevcNvenc(Substitute.For<IHardwareCapabilities>(), Option<string>.None, 8, false);
        encoderNone.OutputOptions.ShouldNotContain("-preset:v");

        var encoderEmpty = new EncoderHevcNvenc(Substitute.For<IHardwareCapabilities>(), Some(string.Empty), 8, false);
        encoderEmpty.OutputOptions.ShouldNotContain("-preset:v");
    }

    [Test]
    [TestCase("ultrafast", "veryfast")]
    [TestCase("superfast", "veryfast")]
    [TestCase("veryfast", "veryfast")]
    [TestCase("faster", "faster")]
    [TestCase("fast", "fast")]
    [TestCase("medium", "medium")]
    [TestCase("slow", "slow")]
    public void Qsv_H264_Should_Map_Presets(string preset, string expected)
    {
        var encoder = new EncoderH264Qsv(Option<string>.None, Some(preset));
        encoder.OutputOptions.ShouldContain("-preset:v");
        encoder.OutputOptions.ShouldContain(expected);
    }

    [Test]
    public void Qsv_H264_Should_Not_Contain_Preset_When_Null_Or_Empty()
    {
        var encoderNone = new EncoderH264Qsv(Option<string>.None, Option<string>.None);
        encoderNone.OutputOptions.ShouldNotContain("-preset:v");

        var encoderEmpty = new EncoderH264Qsv(Option<string>.None, Some(string.Empty));
        encoderEmpty.OutputOptions.ShouldNotContain("-preset:v");
    }

    [Test]
    [TestCase("ultrafast", "veryfast")]
    [TestCase("superfast", "veryfast")]
    [TestCase("fast", "fast")]
    [TestCase("slow", "slow")]
    public void Qsv_Hevc_Should_Map_Presets(string preset, string expected)
    {
        var encoder = new EncoderHevcQsv(Some(preset));
        encoder.OutputOptions.ShouldContain("-preset:v");
        encoder.OutputOptions.ShouldContain(expected);
    }

    [Test]
    public void Qsv_Hevc_Should_Not_Contain_Preset_When_Null_Or_Empty()
    {
        var encoderNone = new EncoderHevcQsv(Option<string>.None);
        encoderNone.OutputOptions.ShouldNotContain("-preset:v");

        var encoderEmpty = new EncoderHevcQsv(Some(string.Empty));
        encoderEmpty.OutputOptions.ShouldNotContain("-preset:v");
    }

    [Test]
    public void GopOutputOption_Should_Emit_Gop_Argument()
    {
        var step = new GopOutputOption(60);
        step.OutputOptions.ShouldBe(["-g", "60"]);

        var state = new FrameState(
            false,
            false,
            VideoFormat.H264,
            Option<string>.None,
            Option<string>.None,
            false,
            Option<IPixelFormat>.None,
            new FrameSize(1920, 1080),
            new FrameSize(1920, 1080),
            Option<FrameSize>.None,
            FFmpegFilterMode.Software,
            false,
            Option<FrameRate>.None,
            Option<int>.None,
            Option<int>.None,
            Option<int>.None,
            false,
            false);

        FrameState nextState = step.NextState(state);
        nextState.GopSize.ShouldBe(Some(60));
    }

    [Test]
    public void Pipeline_Software_Should_Include_FPS_GOP_And_Preset_When_Specified()
    {
        (VideoInputFile videoInputFile, AudioInputFile audioInputFile) = CreateTestInputs();

        var desiredState = new FrameState(
            Realtime: true,
            InfiniteLoop: false,
            VideoFormat: VideoFormat.H264,
            VideoProfile: VideoProfile.High,
            VideoPreset: Some("faster"),
            AllowBFrames: false,
            PixelFormat: new PixelFormatYuv420P(),
            ScaledSize: new FrameSize(1920, 1080),
            PaddedSize: new FrameSize(1920, 1080),
            CroppedSize: Option<FrameSize>.None,
            PadMode: FFmpegFilterMode.Software,
            IsAnamorphic: false,
            FrameRate: Some(new FrameRate("29.97")),
            VideoBitrate: 2000,
            VideoBufferSize: 4000,
            VideoTrackTimeScale: 90000,
            ColorsAreBt709: false,
            Deinterlaced: false,
            GopSize: Some(60));

        var ffmpegState = CreateTestFFmpegState(HardwareAccelerationMode.None, OutputFormatKind.MpegTs);

        var builder = new SoftwarePipelineBuilder(
            new PipelineBuilderBaseTests.DefaultFFmpegCapabilities(),
            HardwareAccelerationMode.None,
            videoInputFile,
            audioInputFile,
            None,
            None,
            Option<GraphicsEngineInput>.None,
            "",
            "",
            _logger);

        FFmpegPipeline result = builder.Build(ffmpegState, desiredState);
        string command = PrintCommand(videoInputFile, audioInputFile, result);

        command.ShouldContain("-r 29.97 -vsync cfr");
        command.ShouldContain("-g 60");
        command.ShouldContain("-preset:v faster");
    }

    [Test]
    public void Pipeline_Software_Should_Maintain_Behavior_When_Parameters_Are_Null()
    {
        (VideoInputFile videoInputFile, AudioInputFile audioInputFile) = CreateTestInputs();

        var desiredState = new FrameState(
            Realtime: true,
            InfiniteLoop: false,
            VideoFormat: VideoFormat.H264,
            VideoProfile: VideoProfile.High,
            VideoPreset: Option<string>.None,
            AllowBFrames: false,
            PixelFormat: new PixelFormatYuv420P(),
            ScaledSize: new FrameSize(1920, 1080),
            PaddedSize: new FrameSize(1920, 1080),
            CroppedSize: Option<FrameSize>.None,
            PadMode: FFmpegFilterMode.Software,
            IsAnamorphic: false,
            FrameRate: Option<FrameRate>.None,
            VideoBitrate: 2000,
            VideoBufferSize: 4000,
            VideoTrackTimeScale: 90000,
            ColorsAreBt709: false,
            Deinterlaced: false,
            GopSize: Option<int>.None);

        var ffmpegState = CreateTestFFmpegState(HardwareAccelerationMode.None, OutputFormatKind.MpegTs);

        var builder = new SoftwarePipelineBuilder(
            new PipelineBuilderBaseTests.DefaultFFmpegCapabilities(),
            HardwareAccelerationMode.None,
            videoInputFile,
            audioInputFile,
            None,
            None,
            Option<GraphicsEngineInput>.None,
            "",
            "",
            _logger);

        FFmpegPipeline result = builder.Build(ffmpegState, desiredState);
        string command = PrintCommand(videoInputFile, audioInputFile, result);

        command.ShouldNotContain("-r ");
        command.ShouldNotContain("-g ");
        command.ShouldNotContain("-preset:v");
    }

    [Test]
    public void Pipeline_Hls_Should_Use_GopSize_When_Specified()
    {
        (VideoInputFile videoInputFile, AudioInputFile audioInputFile) = CreateTestInputs();

        var desiredState = new FrameState(
            Realtime: true,
            InfiniteLoop: false,
            VideoFormat: VideoFormat.H264,
            VideoProfile: VideoProfile.High,
            VideoPreset: Some("medium"),
            AllowBFrames: false,
            PixelFormat: new PixelFormatYuv420P(),
            ScaledSize: new FrameSize(1920, 1080),
            PaddedSize: new FrameSize(1920, 1080),
            CroppedSize: Option<FrameSize>.None,
            PadMode: FFmpegFilterMode.Software,
            IsAnamorphic: false,
            FrameRate: Some(new FrameRate("30")),
            VideoBitrate: 2000,
            VideoBufferSize: 4000,
            VideoTrackTimeScale: 90000,
            ColorsAreBt709: false,
            Deinterlaced: false,
            GopSize: Some(15));

        var ffmpegState = CreateTestFFmpegState(HardwareAccelerationMode.None, OutputFormatKind.Hls);

        var builder = new SoftwarePipelineBuilder(
            new PipelineBuilderBaseTests.DefaultFFmpegCapabilities(),
            HardwareAccelerationMode.None,
            videoInputFile,
            audioInputFile,
            None,
            None,
            Option<GraphicsEngineInput>.None,
            "",
            "",
            _logger);

        FFmpegPipeline result = builder.Build(ffmpegState, desiredState);
        string command = PrintCommand(videoInputFile, audioInputFile, result);

        command.ShouldContain("-r 30 -vsync cfr");
        command.ShouldContain("-g 15");
        command.ShouldContain("-preset:v medium");
    }

    [Test]
    public void Pipeline_Hls_Should_Calculate_Default_Gop_When_GopSize_Is_Null()
    {
        (VideoInputFile videoInputFile, AudioInputFile audioInputFile) = CreateTestInputs();

        var desiredState = new FrameState(
            Realtime: true,
            InfiniteLoop: false,
            VideoFormat: VideoFormat.H264,
            VideoProfile: VideoProfile.High,
            VideoPreset: Option<string>.None,
            AllowBFrames: false,
            PixelFormat: new PixelFormatYuv420P(),
            ScaledSize: new FrameSize(1920, 1080),
            PaddedSize: new FrameSize(1920, 1080),
            CroppedSize: Option<FrameSize>.None,
            PadMode: FFmpegFilterMode.Software,
            IsAnamorphic: false,
            FrameRate: Option<FrameRate>.None,
            VideoBitrate: 2000,
            VideoBufferSize: 4000,
            VideoTrackTimeScale: 90000,
            ColorsAreBt709: false,
            Deinterlaced: false,
            GopSize: Option<int>.None);

        var ffmpegState = CreateTestFFmpegState(HardwareAccelerationMode.None, OutputFormatKind.Hls);

        var builder = new SoftwarePipelineBuilder(
            new PipelineBuilderBaseTests.DefaultFFmpegCapabilities(),
            HardwareAccelerationMode.None,
            videoInputFile,
            audioInputFile,
            None,
            None,
            Option<GraphicsEngineInput>.None,
            "",
            "",
            _logger);

        FFmpegPipeline result = builder.Build(ffmpegState, desiredState);
        string command = PrintCommand(videoInputFile, audioInputFile, result);

        // Com FrameRate default de 24 e KeyframeIntervalSeconds de 2, gop = 48
        command.ShouldContain("-g 48");
        command.ShouldNotContain("-preset:v");
    }

    [Test]
    public void Pipeline_Nvenc_Should_Include_FPS_GOP_And_Mapped_Preset()
    {
        (VideoInputFile videoInputFile, AudioInputFile audioInputFile) = CreateTestInputs();

        var desiredState = new FrameState(
            Realtime: true,
            InfiniteLoop: false,
            VideoFormat: VideoFormat.H264,
            VideoProfile: VideoProfile.High,
            VideoPreset: Some("superfast"),
            AllowBFrames: false,
            PixelFormat: new PixelFormatYuv420P(),
            ScaledSize: new FrameSize(1920, 1080),
            PaddedSize: new FrameSize(1920, 1080),
            CroppedSize: Option<FrameSize>.None,
            PadMode: FFmpegFilterMode.Software,
            IsAnamorphic: false,
            FrameRate: Some(new FrameRate("60")),
            VideoBitrate: 2000,
            VideoBufferSize: 4000,
            VideoTrackTimeScale: 90000,
            ColorsAreBt709: false,
            Deinterlaced: false,
            GopSize: Some(120));

        var ffmpegState = CreateTestFFmpegState(HardwareAccelerationMode.Nvenc, OutputFormatKind.MpegTs);

        var builder = new NvidiaPipelineBuilder(
            new PipelineBuilderBaseTests.DefaultFFmpegCapabilities(),
            new DefaultHardwareCapabilities(),
            HardwareAccelerationMode.Nvenc,
            videoInputFile,
            audioInputFile,
            None,
            None,
            Option<GraphicsEngineInput>.None,
            "",
            "",
            _logger);

        FFmpegPipeline result = builder.Build(ffmpegState, desiredState);
        string command = PrintCommand(videoInputFile, audioInputFile, result);

        command.ShouldContain("-r 60 -vsync cfr");
        command.ShouldContain("-g 120");
        command.ShouldContain("-c:v h264_nvenc");
        command.ShouldContain("-preset:v p2");
    }

    [Test]
    public void Pipeline_Nvenc_Should_Maintain_Behavior_When_Parameters_Are_Null()
    {
        (VideoInputFile videoInputFile, AudioInputFile audioInputFile) = CreateTestInputs();

        var desiredState = new FrameState(
            Realtime: true,
            InfiniteLoop: false,
            VideoFormat: VideoFormat.H264,
            VideoProfile: VideoProfile.High,
            VideoPreset: Option<string>.None,
            AllowBFrames: false,
            PixelFormat: new PixelFormatYuv420P(),
            ScaledSize: new FrameSize(1920, 1080),
            PaddedSize: new FrameSize(1920, 1080),
            CroppedSize: Option<FrameSize>.None,
            PadMode: FFmpegFilterMode.Software,
            IsAnamorphic: false,
            FrameRate: Option<FrameRate>.None,
            VideoBitrate: 2000,
            VideoBufferSize: 4000,
            VideoTrackTimeScale: 90000,
            ColorsAreBt709: false,
            Deinterlaced: false,
            GopSize: Option<int>.None);

        var ffmpegState = CreateTestFFmpegState(HardwareAccelerationMode.Nvenc, OutputFormatKind.MpegTs);

        var builder = new NvidiaPipelineBuilder(
            new PipelineBuilderBaseTests.DefaultFFmpegCapabilities(),
            new DefaultHardwareCapabilities(),
            HardwareAccelerationMode.Nvenc,
            videoInputFile,
            audioInputFile,
            None,
            None,
            Option<GraphicsEngineInput>.None,
            "",
            "",
            _logger);

        FFmpegPipeline result = builder.Build(ffmpegState, desiredState);
        string command = PrintCommand(videoInputFile, audioInputFile, result);

        command.ShouldNotContain("-r ");
        command.ShouldNotContain("-g ");
        command.ShouldNotContain("-preset:v");
        command.ShouldContain("-c:v h264_nvenc");
    }

    [Test]
    public void Pipeline_Qsv_Should_Include_FPS_GOP_And_Mapped_Preset()
    {
        (VideoInputFile videoInputFile, AudioInputFile audioInputFile) = CreateTestInputs();

        var desiredState = new FrameState(
            Realtime: true,
            InfiniteLoop: false,
            VideoFormat: VideoFormat.H264,
            VideoProfile: VideoProfile.High,
            VideoPreset: Some("ultrafast"),
            AllowBFrames: false,
            PixelFormat: new PixelFormatYuv420P(),
            ScaledSize: new FrameSize(1920, 1080),
            PaddedSize: new FrameSize(1920, 1080),
            CroppedSize: Option<FrameSize>.None,
            PadMode: FFmpegFilterMode.Software,
            IsAnamorphic: false,
            FrameRate: Some(new FrameRate("30")),
            VideoBitrate: 2000,
            VideoBufferSize: 4000,
            VideoTrackTimeScale: 90000,
            ColorsAreBt709: false,
            Deinterlaced: false,
            GopSize: Some(90));

        var ffmpegState = CreateTestFFmpegState(HardwareAccelerationMode.Qsv, OutputFormatKind.MpegTs);

        var builder = new QsvPipelineBuilder(
            new PipelineBuilderBaseTests.DefaultFFmpegCapabilities(),
            new DefaultHardwareCapabilities(),
            HardwareAccelerationMode.Qsv,
            videoInputFile,
            audioInputFile,
            None,
            None,
            Option<GraphicsEngineInput>.None,
            "",
            "",
            _logger);

        FFmpegPipeline result = builder.Build(ffmpegState, desiredState);
        string command = PrintCommand(videoInputFile, audioInputFile, result);

        command.ShouldContain("-r 30 -vsync cfr");
        command.ShouldContain("-g 90");
        command.ShouldContain("-c:v h264_qsv");
        command.ShouldContain("-preset:v veryfast");
    }

    [Test]
    public void Pipeline_Qsv_Should_Maintain_Behavior_When_Parameters_Are_Null()
    {
        (VideoInputFile videoInputFile, AudioInputFile audioInputFile) = CreateTestInputs();

        var desiredState = new FrameState(
            Realtime: true,
            InfiniteLoop: false,
            VideoFormat: VideoFormat.H264,
            VideoProfile: VideoProfile.High,
            VideoPreset: Option<string>.None,
            AllowBFrames: false,
            PixelFormat: new PixelFormatYuv420P(),
            ScaledSize: new FrameSize(1920, 1080),
            PaddedSize: new FrameSize(1920, 1080),
            CroppedSize: Option<FrameSize>.None,
            PadMode: FFmpegFilterMode.Software,
            IsAnamorphic: false,
            FrameRate: Option<FrameRate>.None,
            VideoBitrate: 2000,
            VideoBufferSize: 4000,
            VideoTrackTimeScale: 90000,
            ColorsAreBt709: false,
            Deinterlaced: false,
            GopSize: Option<int>.None);

        var ffmpegState = CreateTestFFmpegState(HardwareAccelerationMode.Qsv, OutputFormatKind.MpegTs);

        var builder = new QsvPipelineBuilder(
            new PipelineBuilderBaseTests.DefaultFFmpegCapabilities(),
            new DefaultHardwareCapabilities(),
            HardwareAccelerationMode.Qsv,
            videoInputFile,
            audioInputFile,
            None,
            None,
            Option<GraphicsEngineInput>.None,
            "",
            "",
            _logger);

        FFmpegPipeline result = builder.Build(ffmpegState, desiredState);
        string command = PrintCommand(videoInputFile, audioInputFile, result);

        command.ShouldNotContain("-r ");
        command.ShouldNotContain("-g ");
        command.ShouldNotContain("-preset:v");
        command.ShouldContain("-c:v h264_qsv");
    }

    private static (VideoInputFile, AudioInputFile) CreateTestInputs()
    {
        var videoInputFile = new VideoInputFile(
            "/tmp/whatever.mkv",
            new List<VideoStream>
            {
                new(
                    0,
                    VideoFormat.H264,
                    VideoProfile.Main,
                    new PixelFormatYuv420P(),
                    ColorParams.Default,
                    new FrameSize(1920, 1080),
                    "1:1",
                    "16:9",
                    FrameRate.DefaultFrameRate,
                    false,
                    ScanKind.Progressive)
            });

        var audioInputFile = new AudioInputFile(
            "/tmp/whatever.mkv",
            new List<AudioStream> { new(1, AudioFormat.Aac, 2) },
            new AudioState(
                AudioFormat.Aac,
                2,
                320,
                640,
                48,
                false,
                AudioFilter.None,
                Option<double>.None));

        return (videoInputFile, audioInputFile);
    }

    private static FFmpegState CreateTestFFmpegState(
        HardwareAccelerationMode accelMode,
        OutputFormatKind outputFormat) =>
        new(
            false,
            accelMode,
            accelMode,
            Option<string>.None,
            Option<string>.None,
            TimeSpan.FromSeconds(1),
            Option<TimeSpan>.None,
            false,
            Option<string>.None,
            Option<string>.None,
            Option<string>.None,
            Option<string>.None,
            Option<string>.None,
            outputFormat,
            outputFormat is OutputFormatKind.Hls ? Some("/tmp/live.m3u8") : Option<string>.None,
            outputFormat is OutputFormatKind.Hls ? Some("/tmp/live%06d.ts") : Option<string>.None,
            Option<string>.None,
            Option<string>.None,
            TimeSpan.Zero,
            Option<int>.None,
            Option<int>.None,
            false,
            false,
            "linear",
            false);

    private static string PrintCommand(
        VideoInputFile videoInputFile,
        AudioInputFile audioInputFile,
        FFmpegPipeline pipeline)
    {
        IList<string> arguments = CommandGenerator.GenerateArguments(
            videoInputFile,
            audioInputFile,
            None,
            None,
            pipeline.PipelineSteps,
            pipeline.IsIntelVaapiOrQsv);

        return string.Join(" ", arguments);
    }
}
