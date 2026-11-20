#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine.GlobalOption;

public class StandardFormatFlags : GlobalOption
{
    public override string[] GlobalOptions => new[] { "-fflags", "+genpts+discardcorrupt+igndts" };
}
