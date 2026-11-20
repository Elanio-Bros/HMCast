#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine.OutputOption;

public class NoAutoScaleOutputOption : OutputOption
{
    public override string[] OutputOptions => new[] { "-noautoscale" };
}
