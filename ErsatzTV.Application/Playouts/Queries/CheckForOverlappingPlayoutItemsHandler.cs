using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using Microsoft.Extensions.Logging;

namespace ErsatzTV.Application.Playouts;

public class CheckForOverlappingPlayoutItemsHandler(
    IPlayoutRepository playoutRepository,
    ILogger<CheckForOverlappingPlayoutItemsHandler> logger)
    : IRequestHandler<CheckForOverlappingPlayoutItems>
{
    public async Task Handle(CheckForOverlappingPlayoutItems request, CancellationToken cancellationToken)
    {
        List<(DateTime Start, DateTime Finish)> items =
            await playoutRepository.GetPlayoutItemTimes(request.PlayoutId, cancellationToken);

        var hasConflict = false;
        DateTime? maxFinish = null;
        var isFirstItem = true;

        foreach ((DateTime start, DateTime finish) in items)
        {
            if (isFirstItem)
            {
                maxFinish = finish;
                isFirstItem = false;
                continue;
            }

            if (start < maxFinish)
            {
                hasConflict = true;
                break;
            }

            if (finish > maxFinish)
            {
                maxFinish = finish;
            }
        }

        if (hasConflict)
        {
            Option<Channel> maybeChannel =
                await playoutRepository.GetChannelByPlayoutId(request.PlayoutId, cancellationToken);

            foreach (Channel channel in maybeChannel)
            {
                logger.LogWarning(
                    "Playout for channel {ChannelName} has overlapping playout items; this may be a bug.",
                    channel.Name);
            }
        }
    }
}
