#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine.OutputOption;

public class MapAllStreamsOutputOption : OutputOption
{
    public override string[] OutputOptions => new[] { "-map", "0" };
}
