using System.Threading.Channels;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Scheduling;
using ErsatzTV.Infrastructure.Data;
using ErsatzTV.Infrastructure.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ErsatzTV.Application.MediaCollections;

public class ReorderCollectionItemsHandler : IRequestHandler<ReorderCollectionItems, Either<BaseError, Unit>>
{
    private readonly ChannelWriter<IBackgroundServiceRequest> _channel;
    private readonly IDbContextFactory<TvContext> _dbContextFactory;
    private readonly IMediaCollectionRepository _mediaCollectionRepository;

    public ReorderCollectionItemsHandler(
        IDbContextFactory<TvContext> dbContextFactory,
        IMediaCollectionRepository mediaCollectionRepository,
        ChannelWriter<IBackgroundServiceRequest> channel)
    {
        _dbContextFactory = dbContextFactory;
        _mediaCollectionRepository = mediaCollectionRepository;
        _channel = channel;
    }

    public async Task<Either<BaseError, Unit>> Handle(
        ReorderCollectionItems request,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        Validation<BaseError, Collection> validation = await Validate(dbContext, request, cancellationToken);
        return await validation.Match(
            c => ApplyUpdateRequest(dbContext, c, request, cancellationToken),
            error => Task.FromResult<Either<BaseError, Unit>>(error.Join()));
    }

    private async Task<Either<BaseError, Unit>> ApplyUpdateRequest(
        TvContext dbContext,
        Collection collection,
        ReorderCollectionItems request,
        CancellationToken cancellationToken)
    {
        foreach (CollectionItemOrder updateItem in request.Items)
        {
            Option<CollectionItem> maybeCollectionItem = collection.CollectionItems
                .FirstOrDefault(ci => ci.MediaItemId == updateItem.MediaItemId);

            if (maybeCollectionItem.IsNone)
            {
                return BaseError.BadRequest(
                    $"Collection {request.CollectionId} does not contain media item {updateItem.MediaItemId}");
            }

            foreach (CollectionItem collectionItem in maybeCollectionItem)
            {
                collectionItem.OrderIndex = updateItem.OrderIndex;
                collectionItem.CustomIndex = updateItem.OrderIndex;
            }
        }

        if (await dbContext.SaveChangesAsync(cancellationToken) > 0)
        {
            if (_channel is not null && _mediaCollectionRepository is not null)
            {
                foreach (int playoutId in await _mediaCollectionRepository
                             .PlayoutIdsUsingCollection(request.CollectionId))
                {
                    await _channel.WriteAsync(new BuildPlayout(playoutId, PlayoutBuildMode.Refresh), cancellationToken);
                }
            }
        }

        return Unit.Default;
    }

    private static Task<Validation<BaseError, Collection>> Validate(
        TvContext dbContext,
        ReorderCollectionItems request,
        CancellationToken cancellationToken) =>
        dbContext.Collections
            .Include(c => c.CollectionItems)
            .SelectOneAsync(c => c.Id, c => c.Id == request.CollectionId, cancellationToken)
            .Map(o => o.ToValidation(BaseError.NotFound("Collection does not exist.")));
}
