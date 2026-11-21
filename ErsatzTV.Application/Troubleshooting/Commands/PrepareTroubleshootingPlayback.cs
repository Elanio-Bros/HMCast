using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.FFmpeg;

namespace ErsatzTV.Application.Troubleshooting;

public record PrepareTroubleshootingPlayback(
    Guid SessionId,
    int MediaItemId,
    int ChannelId,
    int FFmpegProfileId,
    string StreamSelector,
    int? SubtitleId,
    string MusicVideoCreditsTemplate,
    Option<int> SeekSeconds,
    Option<DateTimeOffset> Start)
    : IRequest<Either<BaseError, PlayoutItemResult>>;
