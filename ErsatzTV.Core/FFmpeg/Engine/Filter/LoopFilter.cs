#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine.Filter;

public class LoopFilter : BaseFilter
{
    public override string Filter => "loop=-1:1";
    public override FrameState NextState(FrameState currentState) => currentState;
}
