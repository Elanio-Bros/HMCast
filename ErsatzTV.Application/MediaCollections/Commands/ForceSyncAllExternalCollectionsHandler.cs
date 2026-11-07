using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Infrastructure.Data;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ErsatzTV.Application.MediaCollections;

public class ForceSyncAllExternalCollectionsHandler(
    IDbContextFactory<TvContext> dbContextFactory,
    IMediator mediator,
    ILogger<ForceSyncAllExternalCollectionsHandler> logger)
    : IRequestHandler<ForceSyncAllExternalCollections, Either<BaseError, List<ExternalCollection>>>
{
    public async Task<Either<BaseError, List<ExternalCollection>>> Handle(
        ForceSyncAllExternalCollections request,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        List<int> ids = await dbContext.ExternalCollections
            .Select(e => e.Id)
            .ToListAsync(cancellationToken);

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
