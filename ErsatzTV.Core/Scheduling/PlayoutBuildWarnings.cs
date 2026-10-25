namespace ErsatzTV.Core.Scheduling;

public class PlayoutBuildWarnings
{
    public void Merge(PlayoutBuildWarnings warnings)
    {
        DurationFillerSkipped += warnings.DurationFillerSkipped;
    }

    public int DurationFillerSkipped { get; set; }
}
