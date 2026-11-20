#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine.OutputOption;

public class FastStartOutputOption : OutputOption
{
    public override string[] OutputOptions => new[] { "-movflags", "+faststart" };
}
