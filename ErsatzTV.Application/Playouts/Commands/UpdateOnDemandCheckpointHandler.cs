using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using Microsoft.Extensions.Logging;

namespace ErsatzTV.Application.Playouts;

public class UpdateOnDemandCheckpointHandler(
    IPlayoutRepository playoutRepository,
    IConfigElementRepository configElementRepository,
    ILogger<UpdateOnDemandCheckpointHandler> logger)
    : IRequestHandler<UpdateOnDemandCheckpoint>
{
    public async Task Handle(UpdateOnDemandCheckpoint request, CancellationToken cancellationToken)
    {
        Option<Playout> maybePlayout =
            await playoutRepository.GetByChannelNumberWithChannelAndItems(request.ChannelNumber, cancellationToken);

        foreach (Playout playout in maybePlayout)
        {
            if (playout.Channel.PlayoutMode is not ChannelPlayoutMode.OnDemand)
            {
                return;
            }

            DateTimeOffset checkpoint = playout.OnDemandCheckpoint ?? SystemTime.MinValueUtc;

            int timeout = await (await configElementRepository.GetValue<int>(
                    ConfigElementKey.FFmpegSegmenterTimeout,
                    cancellationToken))
                .IfNoneAsync(60);

            // don't move checkpoint back in time
            DateTimeOffset newCheckpoint = request.Checkpoint - TimeSpan.FromSeconds(timeout);
            if (newCheckpoint > checkpoint)
            {
                checkpoint = newCheckpoint;
            }

            // don't checkpoint before the first item
            // this could happen if you watch a new playout for less time than the segmenter timeout
            if (playout.Items.Count > 0)
            {
                DateTimeOffset minStart = playout.Items.Min(p => p.StartOffset);
                if (checkpoint < minStart)
                {
                    checkpoint = minStart;
                }
            }

            logger.LogDebug(
                "Updating on demand checkpoint for channel {Number} - {Name} to {Checkpoint}",
                playout.Channel.Number,
                playout.Channel.Name,
                checkpoint);

            await playoutRepository.UpdateOnDemandCheckpoint(playout.Id, checkpoint, cancellationToken);
        }
    }
}
