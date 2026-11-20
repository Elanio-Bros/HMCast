#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine.OutputOption;

public class ShortestOutputOption : OutputOption
{
    public override string[] OutputOptions => ["-shortest"];
}
