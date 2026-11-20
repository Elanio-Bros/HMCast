#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine.GlobalOption;

public class HideBannerOption : GlobalOption
{
    public override string[] GlobalOptions => new[] { "-hide_banner" };
}
