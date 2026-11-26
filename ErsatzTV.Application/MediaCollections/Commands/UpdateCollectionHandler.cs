using System.Threading.Channels;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Core;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Search;
using ErsatzTV.Core.Scheduling;

namespace ErsatzTV.Application.MediaCollections;

public class UpdateCollectionHandler(
    IMediaCollectionRepository mediaCollectionRepository,
    ChannelWriter<IBackgroundServiceRequest> channel,
    ISearchTargets searchTargets) : IRequestHandler<UpdateCollection, Either<BaseError, Unit>>
{
    public async Task<Either<BaseError, Unit>> Handle(
        UpdateCollection request,
        CancellationToken cancellationToken)
    {
        Validation<BaseError, string> nameValidation = request.NotEmpty(c => c.Name)
            .Bind(_ => request.NotLongerThan(50)(c => c.Name));

        if (nameValidation.IsFail)
        {
            return nameValidation.FailToSeq().Head();
        }

        Either<BaseError, bool> result = await mediaCollectionRepository.UpdateCollection(
            request.CollectionId,
            request.Name,
            request.UseCustomPlaybackOrder,
            cancellationToken);

        foreach (bool saved in result.RightToSeq())
        {
            if (saved && request.UseCustomPlaybackOrder.IsSome)
            {
                foreach (int playoutId in await mediaCollectionRepository.PlayoutIdsUsingCollection(request.CollectionId))
                {
                    await channel.WriteAsync(new BuildPlayout(playoutId, PlayoutBuildMode.Refresh), cancellationToken);
                }
            }

            searchTargets.SearchTargetsChanged();
        }

        return result.Map(_ => Unit.Default);
    }
}
