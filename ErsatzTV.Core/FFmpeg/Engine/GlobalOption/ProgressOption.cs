#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine.GlobalOption;

public class ProgressOption : GlobalOption
{
    public override string[] GlobalOptions => ["-progress", "-"];
}
