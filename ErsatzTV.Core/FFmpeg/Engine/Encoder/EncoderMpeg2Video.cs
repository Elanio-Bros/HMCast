#nullable enable
using ErsatzTV.Core.FFmpeg.Engine.Format;

namespace ErsatzTV.Core.FFmpeg.Engine.Encoder;

public class EncoderMpeg2Video : EncoderBase
{
    public override string Name => "mpeg2video";
    public override StreamKind Kind => StreamKind.Video;

    public override FrameState NextState(FrameState currentState) =>
        currentState with { VideoFormat = VideoFormat.Mpeg2Video };
}
