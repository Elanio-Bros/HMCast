using ErsatzTV.Application.FFmpegProfiles;
using ErsatzTV.Application.Resolutions;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.FFmpeg.Engine;
using ErsatzTV.Core.FFmpeg;

namespace ErsatzTV.ViewModels;

public class FFmpegProfileEditViewModel
{
    public FFmpegProfileEditViewModel()
    {
    }

    public FFmpegProfileEditViewModel(FFmpegProfileViewModel viewModel)
    {
        AudioBitrate = viewModel.AudioBitrate;
        AudioBufferSize = viewModel.AudioBufferSize;
        AudioChannels = viewModel.AudioChannels;
        AudioFormat = viewModel.AudioFormat;
        AudioSampleRate = viewModel.AudioSampleRate;
        NormalizeLoudnessMode = viewModel.NormalizeLoudnessMode;
        TargetLoudness = viewModel.TargetLoudness;
        Id = viewModel.Id;
        Name = viewModel.Name;
        DeinterlaceVideo = viewModel.DeinterlaceVideo;
        Resolution = viewModel.Resolution;
        ScalingBehavior = viewModel.ScalingBehavior;
        ThreadCount = viewModel.ThreadCount;
        NormalizeAudio = viewModel.NormalizeAudio;
        NormalizeVideo = viewModel.NormalizeVideo;
        HardwareAcceleration = viewModel.HardwareAcceleration;
        VaapiDisplay = viewModel.VaapiDisplay;
        VaapiDriver = viewModel.VaapiDriver;
        VaapiDevice = viewModel.VaapiDevice;
        VideoBitrate = viewModel.VideoBitrate;
        VideoBufferSize = viewModel.VideoBufferSize;
        VideoFormat = viewModel.VideoFormat;
        VideoPreset = viewModel.VideoPreset;
        BitDepth = viewModel.BitDepth;
        TonemapAlgorithm = viewModel.TonemapAlgorithm;
        FrameRate = viewModel.FrameRate;
        GopSize = viewModel.GopSize;
        EncoderPreset = viewModel.EncoderPreset ?? viewModel.VideoPreset;
    }

    public int AudioBitrate { get; set; }
    public int AudioBufferSize { get; set; }
    public int AudioChannels { get; set; }

    public FFmpegProfileAudioFormat AudioFormat
    {
        get
        {
            if (field == FFmpegProfileAudioFormat.Copy && NormalizeAudio)
            {
                return FFmpegProfileAudioFormat.Aac;
            }

            return field;
        }

        set;
    }

    public int AudioSampleRate { get; set; }

    public NormalizeLoudnessMode NormalizeLoudnessMode
    {
        get;

        set
        {
            if (field != value)
            {
                field = value;
                if (field is NormalizeLoudnessMode.LoudNorm)
                {
                    TargetLoudness = -16;
                }
                else
                {
                    TargetLoudness = null;
                }
            }
        }
    }

    public double? TargetLoudness { get; set; }
    public int Id { get; set; }
    public string Name { get; set; }
    public bool DeinterlaceVideo { get; set; }
    public ResolutionViewModel Resolution { get; set; }
    public ScalingBehavior ScalingBehavior { get; set; }

    public int ThreadCount { get; set; }
    public bool NormalizeAudio { get; set; }
    public bool NormalizeVideo { get; set; }
    public HardwareAccelerationKind HardwareAcceleration { get; set; }
    public string VaapiDisplay { get; set; }
    public VaapiDriver VaapiDriver { get; set; }
    public string VaapiDevice { get; set; }
    public int VideoBitrate { get; set; }
    public int VideoBufferSize { get; set; }

    public FFmpegProfileVideoFormat VideoFormat
    {
        get
        {
            if (field == FFmpegProfileVideoFormat.Copy && NormalizeVideo)
            {
                return FFmpegProfileVideoFormat.H264;
            }

            return field;
        }

        set;
    }

    public string VideoPreset { get; set; }
    public string FrameRate { get; set; }
    public int? GopSize { get; set; }
    public string EncoderPreset
    {
        get => VideoPreset;
        set => VideoPreset = value;
    }
    public FFmpegProfileBitDepth BitDepth { get; set; }
    public FFmpegProfileTonemapAlgorithm TonemapAlgorithm { get; set; }

    public CreateFFmpegProfile ToCreate() =>
        new(
            Name,
            ThreadCount,
            NormalizeAudio,
            NormalizeVideo,
            HardwareAcceleration,
            VaapiDisplay,
            VaapiDriver,
            VaapiDevice,
            Resolution.Id,
            ScalingBehavior,
            VideoFormat,
            VideoPreset,
            BitDepth,
            VideoBitrate,
            VideoBufferSize,
            TonemapAlgorithm,
            AudioFormat,
            AudioBitrate,
            AudioBufferSize,
            NormalizeLoudnessMode,
            TargetLoudness,
            AudioChannels,
            AudioSampleRate,
            DeinterlaceVideo,
            FrameRate,
            GopSize,
            EncoderPreset
        );

    public UpdateFFmpegProfile ToUpdate() =>
        new(
            Id,
            Name,
            ThreadCount,
            NormalizeAudio,
            NormalizeVideo,
            HardwareAcceleration,
            VaapiDisplay,
            VaapiDriver,
            VaapiDevice,
            Resolution.Id,
            ScalingBehavior,
            VideoFormat,
            VideoPreset,
            BitDepth,
            VideoBitrate,
            VideoBufferSize,
            TonemapAlgorithm,
            AudioFormat,
            AudioBitrate,
            AudioBufferSize,
            NormalizeLoudnessMode,
            TargetLoudness,
            AudioChannels,
            AudioSampleRate,
            DeinterlaceVideo,
            FrameRate,
            GopSize,
            EncoderPreset
        );
}
