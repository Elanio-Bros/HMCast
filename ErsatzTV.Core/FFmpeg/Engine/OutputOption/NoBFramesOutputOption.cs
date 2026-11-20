#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine.OutputOption;

public class NoBFramesOutputOption : OutputOption
{
    public override string[] OutputOptions => ["-bf", "0"];
}
