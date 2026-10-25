using ErsatzTV.Core.Domain;

namespace ErsatzTV.Core.Scheduling;

public record PlayoutSchedulerResult(
    PlayoutBuilderState State,
    List<PlayoutItem> PlayoutItems,
    PlayoutBuildWarnings Warnings,
    TimeSpan RemainingDuration = default)
{
    public TimeSpan Folga => RemainingDuration;

    public void Deconstruct(
        out PlayoutBuilderState state,
        out List<PlayoutItem> playoutItems,
        out PlayoutBuildWarnings warnings)
    {
        state = State;
        playoutItems = PlayoutItems;
        warnings = Warnings;
    }
}
