#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine.Decoder;

public class DecoderMsMpeg4V3 : DecoderBase
{
    public override string Name => "msmpeg4v3";
    protected override FrameDataLocation OutputFrameDataLocation => FrameDataLocation.Software;
}
