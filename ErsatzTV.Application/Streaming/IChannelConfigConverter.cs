using ErsatzTV.Application.Channels;
using ErsatzTV.Application.FFmpegProfiles;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Streaming;
using ErsatzTV.Core.Next;
using ErsatzTV.Core.FFmpeg.Engine;

namespace ErsatzTV.Application.Streaming;

public interface IChannelConfigConverter
{
    Task<Core.Next.Config.ChannelConfig> ToNext(
        ChannelViewModel channel,
        FFmpegProfileViewModel ffmpegProfile,
        Option<FrameRate> targetFramerate,
        CancellationToken cancellationToken);

    GraphicsLayer ToGraphicsLayer(ScreenLayoutElement element, string pngPath = null, ICustomPageRenderer customPageRenderer = null);
}
