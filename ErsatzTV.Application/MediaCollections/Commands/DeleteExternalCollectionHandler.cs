using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Search;
using ErsatzTV.Infrastructure.Data;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ErsatzTV.Application.MediaCollections;

public class DeleteExternalCollectionHandler(
    IDbContextFactory<TvContext> dbContextFactory,
    ISearchTargets searchTargets)
    : IRequestHandler<DeleteExternalCollection, Either<BaseError, Unit>>
{
    public async Task<Either<BaseError, Unit>> Handle(
        DeleteExternalCollection request,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        ExternalCollection externalCollection = await dbContext.ExternalCollections
            .Include(e => e.Collection)
            .FirstOrDefaultAsync(e => e.Id == request.ExternalCollectionId, cancellationToken);

        if (externalCollection is null)
        {
            return BaseError.New($"ExternalCollection with id {request.ExternalCollectionId} not found.");
        }

        if (externalCollection.Collection != null)
        {
            dbContext.Collections.Remove(externalCollection.Collection);
        }

        dbContext.ExternalCollections.Remove(externalCollection);
        await dbContext.SaveChangesAsync(cancellationToken);

        searchTargets.SearchTargetsChanged();

        return Unit.Default;
    }
}
