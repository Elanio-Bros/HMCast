#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine.Filter;

public class AudioPadFilter : BaseFilter
{
    public override string Filter => "apad";

    public override FrameState NextState(FrameState currentState) => currentState;
}
