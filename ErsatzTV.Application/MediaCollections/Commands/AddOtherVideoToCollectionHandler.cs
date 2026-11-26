using System.Threading.Channels;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Application.Search;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Scheduling;

namespace ErsatzTV.Application.MediaCollections;

public class AddOtherVideoToCollectionHandler(
    IMediaCollectionRepository mediaCollectionRepository,
    ChannelWriter<IBackgroundServiceRequest> channel,
    ChannelWriter<ISearchIndexBackgroundServiceRequest> searchChannel)
    : IRequestHandler<AddOtherVideoToCollection, Either<BaseError, Unit>>
{
    public async Task<Either<BaseError, Unit>> Handle(
        AddOtherVideoToCollection request,
        CancellationToken cancellationToken)
    {
        Either<BaseError, bool> result = await mediaCollectionRepository.AddItemToCollection<OtherVideo>(
            request.CollectionId,
            request.OtherVideoId,
            "OtherVideo does not exist",
            cancellationToken);

        foreach (bool saved in result.RightToSeq())
        {
            if (saved)
            {
                await searchChannel.WriteAsync(new ReindexMediaItems([request.OtherVideoId]), cancellationToken);

                foreach (int playoutId in await mediaCollectionRepository.PlayoutIdsUsingCollection(request.CollectionId))
                {
                    await channel.WriteAsync(new BuildPlayout(playoutId, PlayoutBuildMode.Refresh), cancellationToken);
                }
            }
        }

        return result.Map(_ => Unit.Default);
    }
}
