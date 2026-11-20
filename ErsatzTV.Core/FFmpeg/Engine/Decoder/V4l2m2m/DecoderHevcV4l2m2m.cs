#nullable enable
using ErsatzTV.Core.FFmpeg.Engine.Format;

namespace ErsatzTV.Core.FFmpeg.Engine.Decoder.V4l2m2m;

public class DecoderHevcV4l2m2m : DecoderBase
{
    public override string Name => "hevc_v4l2m2m";

    protected override FrameDataLocation OutputFrameDataLocation => FrameDataLocation.Software;

    public override FrameState NextState(FrameState currentState)
    {
        FrameState nextState = base.NextState(currentState);

        return currentState.PixelFormat.Match(
            pixelFormat =>
            {
                if (pixelFormat.BitDepth == 10)
                {
                    return nextState with { PixelFormat = new PixelFormatP010() };
                }

                return nextState with { PixelFormat = new PixelFormatNv12(pixelFormat.Name) };
            },
            () => nextState);
    }
}
