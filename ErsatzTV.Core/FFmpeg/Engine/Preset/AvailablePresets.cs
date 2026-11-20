#nullable enable
using ErsatzTV.Core.FFmpeg.Engine.Format;

namespace ErsatzTV.Core.FFmpeg.Engine.Preset;

public static class AvailablePresets
{
    private static readonly string[] StandardPresets =
    [
        VideoPreset.Ultrafast,
        VideoPreset.Superfast,
        VideoPreset.VeryFast,
        VideoPreset.Faster,
        VideoPreset.Fast,
        VideoPreset.Medium,
        VideoPreset.Slow
    ];

    private static readonly string[] NvencPresets =
    [
        VideoPreset.Ultrafast,
        VideoPreset.Superfast,
        VideoPreset.VeryFast,
        VideoPreset.Faster,
        VideoPreset.Fast,
        VideoPreset.Medium,
        VideoPreset.Slow,
        VideoPreset.LowLatencyHighPerformance,
        VideoPreset.LowLatencyHighQuality,
        VideoPreset.HighPerformance,
        VideoPreset.HighQuality,
        VideoPreset.P1,
        VideoPreset.P2,
        VideoPreset.P3,
        VideoPreset.P4,
        VideoPreset.P5,
        VideoPreset.P6,
        VideoPreset.P7
    ];

    public static ICollection<string> ForAccelAndFormat(
        HardwareAccelerationMode hardwareAccelerationMode,
        string videoFormat,
        int bitDepth) =>
        (hardwareAccelerationMode, videoFormat, bitDepth) switch
        {
            (_, VideoFormat.Copy, _) => Array.Empty<string>(),

            // 10-bit h264 always uses libx264
            (_, VideoFormat.H264, 10) => StandardPresets,

            (HardwareAccelerationMode.Nvenc, VideoFormat.H264, 8) => NvencPresets,
            (HardwareAccelerationMode.Nvenc, VideoFormat.Hevc, _) => NvencPresets,

            (HardwareAccelerationMode.Qsv, VideoFormat.H264 or VideoFormat.Hevc, _) => StandardPresets,

            (HardwareAccelerationMode.None, VideoFormat.H264 or VideoFormat.Hevc, _) => StandardPresets,

            _ => StandardPresets
        };
}
