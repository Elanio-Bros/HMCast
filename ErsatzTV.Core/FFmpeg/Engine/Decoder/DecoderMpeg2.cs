#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine.Decoder;

public class DecoderMpeg2Video : DecoderBase
{
    public override string Name => "mpeg2video";
    protected override FrameDataLocation OutputFrameDataLocation => FrameDataLocation.Software;
}
