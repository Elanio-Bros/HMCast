#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine.Encoder.Nvenc;

public static class NvencPreset
{
    public static string MapPreset(string videoPreset) =>
        (videoPreset ?? string.Empty).ToLowerInvariant() switch
        {
            "ultrafast" => "p1",
            "superfast" => "p2",
            "veryfast" => "p3",
            "faster" => "p4",
            "fast" => "p5",
            "medium" => "p6",
            "slow" => "p7",
            _ => videoPreset ?? string.Empty
        };
}
