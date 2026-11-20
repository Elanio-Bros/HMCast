#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine.Encoder;

public class EncoderPcmS16Le : EncoderBase
{
    public override string Name => "pcm_s16le";

    public override StreamKind Kind => StreamKind.Audio;
}
