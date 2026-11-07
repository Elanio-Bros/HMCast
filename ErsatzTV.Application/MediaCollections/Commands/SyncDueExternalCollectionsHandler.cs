using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Infrastructure.Data;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ErsatzTV.Application.MediaCollections;

public class SyncDueExternalCollectionsHandler(
    IDbContextFactory<TvContext> dbContextFactory,
    IMediator mediator,
    ILogger<SyncDueExternalCollectionsHandler> logger)
    : IRequestHandler<SyncDueExternalCollections, Either<BaseError, List<ExternalCollection>>>
{
    public async Task<Either<BaseError, List<ExternalCollection>>> Handle(
        SyncDueExternalCollections request,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        List<ExternalCollection> autoSyncCollections = await dbContext.ExternalCollections
            .Where(e => e.AutoSync)
            .ToListAsync(cancellationToken);

        var results = new List<ExternalCollection>();
        DateTimeOffset now = DateTimeOffset.UtcNow;

        foreach (ExternalCollection col in autoSyncCollections)
        {
            bool isDue = col.LastSync == null ||
                         now - col.LastSync.Value >= TimeSpan.FromHours(col.SyncFrequencyHours);

            if (isDue)
            {
                logger.LogInformation(
                    "External collection {Name} (Id: {Id}) is due for synchronization (LastSync: {LastSync}, Frequency: {Hours}h)",
                    col.Name,
                    col.Id,
                    col.LastSync,
                    col.SyncFrequencyHours);

                Either<BaseError, ExternalCollection> syncResult = await mediator.Send(
                    new ForceSyncExternalCollection(col.Id),
                    cancellationToken);

                syncResult.Match(
                    synced => results.Add(synced),
                    err => logger.LogWarning("Failed to sync external collection {Id}: {Error}", col.Id, err.Value));
            }
        }

        return results;
    }
}
