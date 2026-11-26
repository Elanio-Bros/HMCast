using System.Threading.Channels;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Application.Search;
using ErsatzTV.Core;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Scheduling;

namespace ErsatzTV.Application.MediaCollections;

public class RemoveItemsFromCollectionHandler(
    IMediaCollectionRepository mediaCollectionRepository,
    ChannelWriter<IBackgroundServiceRequest> channel,
    ChannelWriter<ISearchIndexBackgroundServiceRequest> searchChannel)
    : IRequestHandler<RemoveItemsFromCollection, Either<BaseError, Unit>>
{
    public async Task<Either<BaseError, Unit>> Handle(
        RemoveItemsFromCollection request,
        CancellationToken cancellationToken)
    {
        Either<BaseError, List<int>> result = await mediaCollectionRepository.RemoveItemsFromCollection(
            request.MediaCollectionId,
            request.MediaItemIds,
            cancellationToken);

        foreach (List<int> removedIds in result.RightToSeq())
        {
            if (removedIds.Count != 0)
            {
                await searchChannel.WriteAsync(new ReindexMediaItems(removedIds.ToArray()), cancellationToken);

                foreach (int playoutId in await mediaCollectionRepository.PlayoutIdsUsingCollection(request.MediaCollectionId))
                {
                    await channel.WriteAsync(new BuildPlayout(playoutId, PlayoutBuildMode.Refresh), cancellationToken);
                }
            }
        }

        return result.Map(_ => Unit.Default);
    }
}
