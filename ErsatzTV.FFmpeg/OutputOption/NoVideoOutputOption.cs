namespace ErsatzTV.FFmpeg.OutputOption;

public class NoVideoOutputOption : OutputOption
{
    public override string[] OutputOptions => ["-vn"];
}
