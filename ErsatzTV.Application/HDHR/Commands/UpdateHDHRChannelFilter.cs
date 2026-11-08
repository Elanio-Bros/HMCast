using ErsatzTV.Core;

namespace ErsatzTV.Application.HDHR;

public record UpdateHDHRChannelFilter(List<int> ChannelIds) : IRequest<Either<BaseError, Unit>>;
