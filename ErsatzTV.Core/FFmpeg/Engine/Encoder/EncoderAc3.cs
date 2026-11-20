#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine.Encoder;

public class EncoderAc3 : EncoderBase
{
    public override string Name => "ac3";

    public override StreamKind Kind => StreamKind.Audio;
}
