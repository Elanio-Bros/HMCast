using System.IO.Abstractions;
using System.Threading.Channels;
using ErsatzTV.Application.Channels;
using ErsatzTV.Application.Streaming;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Streaming;
using ErsatzTV.Core.Notifications;
using ErsatzTV.Core.Scheduling;

namespace ErsatzTV.Application.Playouts;

public class DeletePlayoutHandler(
    ChannelWriter<IBackgroundServiceRequest> workerChannel,
    IPlayoutRepository playoutRepository,
    IFileSystem fileSystem,
    IMediator mediator,
    IChannelStreamingReevaluator channelStreamingReevaluator = null)
    : IRequestHandler<DeletePlayout, Either<BaseError, Unit>>
{
    public async Task<Either<BaseError, Unit>> Handle(DeletePlayout request, CancellationToken cancellationToken)
    {
        Option<Playout> maybePlayout =
            await playoutRepository.GetByIdWithChannel(request.PlayoutId, cancellationToken);

        foreach (Playout playout in maybePlayout)
        {
            int channelId = playout.ChannelId;
            await playoutRepository.Delete(playout.Id, cancellationToken);

            // Reconstruir os outros playouts do mesmo canal (janelas efetivas mudam, T11.7)
            List<int> siblingIds = await playoutRepository.GetEnabledSiblingPlayoutIds(
                channelId,
                playout.Id,
                cancellationToken);

            foreach (int siblingId in siblingIds)
            {
                await workerChannel.WriteAsync(new BuildPlayout(siblingId, PlayoutBuildMode.Reset), cancellationToken);
            }

            // delete channel data from channel guide cache
            string cacheFile = Path.Combine(FileSystemLayout.ChannelGuideCacheFolder, $"{playout.Channel.Number}.xml");
            if (fileSystem.File.Exists(cacheFile))
            {
                File.Delete(cacheFile);
            }

            // refresh channel list to remove channel that has no playout
            await workerChannel.WriteAsync(new RefreshChannelList(), cancellationToken);
            await workerChannel.WriteAsync(new SyncNextPlayout(playout.Channel.Number), cancellationToken);

            if (channelStreamingReevaluator != null)
            {
                await channelStreamingReevaluator.ReevaluateChannelIfNeeded(playout.Channel.Number, cancellationToken);
            }

            await mediator.Publish(new PlayoutUpdatedNotification(playout.Id, false), cancellationToken);
        }

        return maybePlayout
            .Map(_ => Unit.Default)
            .ToEither(BaseError.New($"Playout {request.PlayoutId} does not exist."));
    }
}
