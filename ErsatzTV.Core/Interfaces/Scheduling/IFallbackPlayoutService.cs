using ErsatzTV.Core.Domain;

namespace ErsatzTV.Core.Interfaces.Scheduling;

public interface IFallbackPlayoutService
{
    Task<Either<BaseError, PlayoutItemWithPath>> CheckForFallback(
        string channelNumber,
        DateTimeOffset now,
        CancellationToken cancellationToken);
}
