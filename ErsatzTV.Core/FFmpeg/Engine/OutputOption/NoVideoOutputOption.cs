#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine.OutputOption;

public class NoVideoOutputOption : OutputOption
{
    public override string[] OutputOptions => ["-vn"];
}
