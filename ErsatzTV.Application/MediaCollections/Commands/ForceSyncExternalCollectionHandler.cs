using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using MediatR;
using Microsoft.Extensions.Logging;

namespace ErsatzTV.Application.MediaCollections;

public class ForceSyncExternalCollectionHandler(
    IMediaCollectionRepository mediaCollectionRepository,
    IMediator mediator,
    ILogger<ForceSyncExternalCollectionHandler> logger)
    : IRequestHandler<ForceSyncExternalCollection, Either<BaseError, ExternalCollection>>
{
    public async Task<Either<BaseError, ExternalCollection>> Handle(
        ForceSyncExternalCollection request,
        CancellationToken cancellationToken)
    {
        Option<ExternalCollection> maybeExternalCollection =
            await mediaCollectionRepository.GetExternalCollectionById(request.ExternalCollectionId, cancellationToken);

        if (maybeExternalCollection.IsNone)
        {
            return BaseError.New($"ExternalCollection with id {request.ExternalCollectionId} not found.");
        }

        ExternalCollection externalCollection = maybeExternalCollection.First();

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
                        await mediaCollectionRepository.RecordExternalCollectionSyncFailure(
                            externalCollection.Id,
                            errorMsg,
                            cancellationToken);
                        return BaseError.New(errorMsg);
                    }

                    Either<BaseError, ExternalCollection> syncResult = await mediator.Send(syncCommand, cancellationToken);

                    return await syncResult.Match<Task<Either<BaseError, ExternalCollection>>>(
                        success =>
                        {
                            logger.LogInformation(
                                "Successfully synced external collection {Name} (Id: {Id})",
                                success.Name,
                                success.Id);
                            return Task.FromResult<Either<BaseError, ExternalCollection>>(success);
                        },
                        async error =>
                        {
                            logger.LogWarning(
                                "Failed to sync external collection {Id}: {Error}",
                                externalCollection.Id,
                                error.Value);

                            await mediaCollectionRepository.RecordExternalCollectionSyncFailure(
                                externalCollection.Id,
                                error.Value,
                                cancellationToken);
                            return error;
                        });
                }
                default:
                {
                    string errorMsg = $"Unsupported external collection provider: {externalCollection.Provider}";
                    await mediaCollectionRepository.RecordExternalCollectionSyncFailure(
                        externalCollection.Id,
                        errorMsg,
                        cancellationToken);
                    return BaseError.New(errorMsg);
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unexpected error syncing external collection {Id}", externalCollection.Id);
            await mediaCollectionRepository.RecordExternalCollectionSyncFailure(
                externalCollection.Id,
                $"Exception: {ex.Message}",
                cancellationToken);
            return BaseError.New(ex.Message);
        }
    }
}
