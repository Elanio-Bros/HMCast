#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine.Encoder.Qsv;

public static class QsvPreset
{
    public static string MapPreset(string videoPreset) =>
        (videoPreset ?? string.Empty).ToLowerInvariant() switch
        {
            "ultrafast" or "superfast" => "veryfast",
            "veryfast" => "veryfast",
            "faster" => "faster",
            "fast" => "fast",
            "medium" => "medium",
            "slow" => "slow",
            _ => videoPreset ?? string.Empty
        };
}
