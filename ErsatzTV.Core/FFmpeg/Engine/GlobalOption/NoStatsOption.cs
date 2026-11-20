#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine.GlobalOption;

public class NoStatsOption : GlobalOption
{
    public override string[] GlobalOptions => ["-nostats"];
}
