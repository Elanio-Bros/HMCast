#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine.GlobalOption;

public class LoglevelErrorOption : GlobalOption
{
    public override string[] GlobalOptions => new[] { "-loglevel", "error" };
}
