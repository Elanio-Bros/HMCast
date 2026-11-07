using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Infrastructure.Data;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ErsatzTV.Application.MediaCollections;

public class ForceSyncExternalCollectionHandler(
    IDbContextFactory<TvContext> dbContextFactory,
    IMediator mediator,
    ILogger<ForceSyncExternalCollectionHandler> logger)
    : IRequestHandler<ForceSyncExternalCollection, Either<BaseError, ExternalCollection>>
{
    public async Task<Either<BaseError, ExternalCollection>> Handle(
        ForceSyncExternalCollection request,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        ExternalCollection externalCollection = await dbContext.ExternalCollections
            .FirstOrDefaultAsync(e => e.Id == request.ExternalCollectionId, cancellationToken);

        if (externalCollection is null)
        {
            return BaseError.New($"ExternalCollection with id {request.ExternalCollectionId} not found.");
        }

        try
        {
            switch (externalCollection.Provider)
            {
                case ExternalCollectionProvider.Trakt:
                {
                    SyncTraktExternalCollection syncCommand;
                    if (!string.IsNullOrWhiteSpace(externalCollection.Url))
                    {
                        syncCommand = SyncTraktExternalCollection.FromUrl(
                            externalCollection.Url,
                            externalCollection.SyncFrequencyHours,
                            externalCollection.AutoSync);
                    }
                    else if (!string.IsNullOrWhiteSpace(externalCollection.ExternalId) && externalCollection.ExternalId.Contains('/'))
                    {
                        string[] parts = externalCollection.ExternalId.Split('/');
                        syncCommand = SyncTraktExternalCollection.FromUserAndList(
                            parts[0],
                            parts[1],
                            externalCollection.SyncFrequencyHours,
                            externalCollection.AutoSync);
                    }
                    else
                    {
                        string errorMsg = $"ExternalCollection {externalCollection.Id} has invalid Url and ExternalId.";
                        externalCollection.LastSync = DateTimeOffset.UtcNow;
                        externalCollection.LastSyncResult = errorMsg;
                        await dbContext.SaveChangesAsync(cancellationToken);
                        return BaseError.New(errorMsg);
                    }

                    Either<BaseError, ExternalCollection> syncResult = await mediator.Send(syncCommand, cancellationToken);

                    return await syncResult.Match<Task<Either<BaseError, ExternalCollection>>>(
                        async success =>
                        {
                            logger.LogInformation(
                                "Successfully synced external collection {Name} (Id: {Id})",
                                success.Name,
                                success.Id);
                            return success;
                        },
                        async error =>
                        {
                            logger.LogWarning(
                                "Failed to sync external collection {Id}: {Error}",
                                externalCollection.Id,
                                error.Value);

                            externalCollection.LastSync = DateTimeOffset.UtcNow;
                            externalCollection.LastSyncResult = error.Value;
                            await dbContext.SaveChangesAsync(cancellationToken);
                            return error;
                        });
                }
                default:
                {
                    string errorMsg = $"Unsupported external collection provider: {externalCollection.Provider}";
                    externalCollection.LastSync = DateTimeOffset.UtcNow;
                    externalCollection.LastSyncResult = errorMsg;
                    await dbContext.SaveChangesAsync(cancellationToken);
                    return BaseError.New(errorMsg);
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unexpected error syncing external collection {Id}", externalCollection.Id);
            externalCollection.LastSync = DateTimeOffset.UtcNow;
            externalCollection.LastSyncResult = $"Exception: {ex.Message}";
            await dbContext.SaveChangesAsync(cancellationToken);
            return BaseError.New(ex.Message);
        }
    }
}
