#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine.InputOption;

public class NoStandardInputOption : GlobalOption.GlobalOption
{
    public override string[] GlobalOptions => new[] { "-nostdin" };
}
