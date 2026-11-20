using ErsatzTV.Core.FFmpeg;
using System.Collections.Immutable;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.FFmpeg.Engine;

namespace ErsatzTV.Core.Interfaces.FFmpeg;


public interface IFFmpegStreamSelector
{
    Task<Domain.MediaStream> SelectVideoStream(MediaVersion version);

    Task<Option<Domain.MediaStream>> SelectAudioStream(
        MediaItemAudioVersion version,
        StreamingMode streamingMode,
        Channel channel,
        string preferredAudioLanguage,
        string preferredAudioTitle,
        bool shouldLogMessages,
        CancellationToken cancellationToken);

    Task<Option<Subtitle>> SelectSubtitleStream(
        ImmutableList<Subtitle> subtitles,
        Channel channel,
        string preferredSubtitleLanguage,
        ChannelSubtitleMode subtitleMode,
        bool shouldLogMessages,
        CancellationToken cancellationToken);
}
