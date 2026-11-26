using System.Threading.Channels;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Core;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Scheduling;

namespace ErsatzTV.Application.MediaCollections;

public class ReorderCollectionItemsHandler(
    IMediaCollectionRepository mediaCollectionRepository,
    ChannelWriter<IBackgroundServiceRequest> channel)
    : IRequestHandler<ReorderCollectionItems, Either<BaseError, Unit>>
{
    public async Task<Either<BaseError, Unit>> Handle(
        ReorderCollectionItems request,
        CancellationToken cancellationToken)
    {
        Either<BaseError, bool> result = await mediaCollectionRepository.ReorderCollectionItems(
            request.CollectionId,
            request.Items.Select(i => (i.MediaItemId, i.OrderIndex)).ToList(),
            cancellationToken);

        foreach (bool saved in result.RightToSeq())
        {
            if (saved && channel is not null)
            {
                foreach (int playoutId in await mediaCollectionRepository.PlayoutIdsUsingCollection(request.CollectionId))
                {
                    await channel.WriteAsync(new BuildPlayout(playoutId, PlayoutBuildMode.Refresh), cancellationToken);
                }
            }
        }

        return result.Map(_ => Unit.Default);
    }
}
