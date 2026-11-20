#nullable enable
using ErsatzTV.Core.FFmpeg.Engine.Format;

namespace ErsatzTV.Core.FFmpeg.Engine.Filter;

public class OverlayGraphicsEngineFilter(IPixelFormat outputPixelFormat) : BaseFilter
{
    public override string Filter
    {
        get
        {
            string extraFormat = outputPixelFormat.BitDepth == 10 ? ",format=p010le" : string.Empty;
            return $"overlay=format={(outputPixelFormat.BitDepth == 10 ? "yuv420p10" : "0")}{extraFormat}";
        }
    }

    public override FrameState NextState(FrameState currentState) =>
        currentState with { FrameDataLocation = FrameDataLocation.Software };
}
