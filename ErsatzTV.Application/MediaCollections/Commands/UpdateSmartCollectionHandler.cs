using System.Threading.Channels;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Core;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Search;
using ErsatzTV.Core.Scheduling;
using ErsatzTV.Core.Search;

namespace ErsatzTV.Application.MediaCollections;

public class
    UpdateSmartCollectionHandler(
        IMediaCollectionRepository mediaCollectionRepository,
        ChannelWriter<IBackgroundServiceRequest> channel,
        ISearchTargets searchTargets,
        ISmartCollectionCache smartCollectionCache) : IRequestHandler<UpdateSmartCollection,
    Either<BaseError, UpdateSmartCollectionResult>>
{
    public async Task<Either<BaseError, UpdateSmartCollectionResult>> Handle(
        UpdateSmartCollection request,
        CancellationToken cancellationToken)
    {
        Validation<BaseError, string> nameValidation = request.NotEmpty(c => c.Name)
            .Bind(_ => request.NotLongerThan(50)(c => c.Name));

        if (nameValidation.IsFail)
        {
            return nameValidation.FailToSeq().Head();
        }

        Either<BaseError, bool> result = await mediaCollectionRepository.UpdateSmartCollection(
            request.Id,
            request.Name,
            request.Query,
            cancellationToken);

        foreach (bool saved in result.RightToSeq())
        {
            if (saved)
            {
                searchTargets.SearchTargetsChanged();
                await smartCollectionCache.Refresh(cancellationToken);

                foreach (int playoutId in await mediaCollectionRepository.PlayoutIdsUsingSmartCollection(request.Id))
                {
                    await channel.WriteAsync(new BuildPlayout(playoutId, PlayoutBuildMode.Refresh), cancellationToken);
                }
            }
        }

        return result.Map(_ => new UpdateSmartCollectionResult(request.Id));
    }
}
