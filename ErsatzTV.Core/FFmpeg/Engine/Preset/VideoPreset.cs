#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine.Preset;

public static class VideoPreset
{
    public const string Unset = "";

    // Padrão / Software
    public const string Ultrafast = "ultrafast";
    public const string Superfast = "superfast";
    public const string VeryFast = "veryfast";
    public const string Faster = "faster";
    public const string Fast = "fast";
    public const string Medium = "medium";
    public const string Slow = "slow";
    public const string Slower = "slower";
    public const string VerySlow = "veryslow";

    // NVENC legado / específico
    public const string LowLatencyHighPerformance = "llhp";
    public const string LowLatencyHighQuality = "llhq";
    public const string HighPerformance = "hp";
    public const string HighQuality = "hq";
    public const string P1 = "p1";
    public const string P2 = "p2";
    public const string P3 = "p3";
    public const string P4 = "p4";
    public const string P5 = "p5";
    public const string P6 = "p6";
    public const string P7 = "p7";
}
