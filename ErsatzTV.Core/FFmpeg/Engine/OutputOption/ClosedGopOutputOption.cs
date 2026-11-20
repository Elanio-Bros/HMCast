#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine.OutputOption;

public class ClosedGopOutputOption : OutputOption
{
    public override string[] OutputOptions => new[] { "-flags", "cgop" };
}
