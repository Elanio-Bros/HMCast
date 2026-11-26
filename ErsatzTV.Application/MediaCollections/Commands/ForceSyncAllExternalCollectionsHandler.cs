using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using MediatR;
using Microsoft.Extensions.Logging;

namespace ErsatzTV.Application.MediaCollections;

public class ForceSyncAllExternalCollectionsHandler(
    IMediaCollectionRepository mediaCollectionRepository,
    IMediator mediator,
    ILogger<ForceSyncAllExternalCollectionsHandler> logger)
    : IRequestHandler<ForceSyncAllExternalCollections, Either<BaseError, List<ExternalCollection>>>
{
    public async Task<Either<BaseError, List<ExternalCollection>>> Handle(
        ForceSyncAllExternalCollections request,
        CancellationToken cancellationToken)
    {
        List<int> ids = await mediaCollectionRepository.GetAllExternalCollectionIds(cancellationToken);

        var results = new List<ExternalCollection>();
        foreach (int id in ids)
        {
            Either<BaseError, ExternalCollection> syncResult = await mediator.Send(
                new ForceSyncExternalCollection(id),
                cancellationToken);

            syncResult.Match(
                col => results.Add(col),
                err => logger.LogWarning("Failed to force sync external collection {Id}: {Error}", id, err.Value));
        }

        return results;
    }
}
