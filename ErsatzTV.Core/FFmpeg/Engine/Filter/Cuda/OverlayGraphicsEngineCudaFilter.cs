#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine.Filter.Cuda;

public class OverlayGraphicsEngineCudaFilter : BaseFilter
{
    public override string Filter => "overlay_cuda";

    public override FrameState NextState(FrameState currentState) =>
        currentState with { FrameDataLocation = FrameDataLocation.Hardware };
}
