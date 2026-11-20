using ErsatzTV.Core;
using ErsatzTV.Core.FFmpeg;
using ErsatzTV.Core.FFmpeg.Engine;

namespace ErsatzTV.Application.Streaming;

public record GetLastPtsTime(IHlsInitSegmentCache InitSegmentCache, string ChannelNumber)
    : IRequest<Either<BaseError, PtsTime>>;
