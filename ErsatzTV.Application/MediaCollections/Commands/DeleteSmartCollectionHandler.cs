using ErsatzTV.Core;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Search;
using ErsatzTV.Core.Search;

namespace ErsatzTV.Application.MediaCollections;

public class DeleteSmartCollectionHandler(
    IMediaCollectionRepository mediaCollectionRepository,
    ISearchTargets searchTargets,
    ISmartCollectionCache smartCollectionCache) : IRequestHandler<DeleteSmartCollection, Either<BaseError, Unit>>
{
    public async Task<Either<BaseError, Unit>> Handle(
        DeleteSmartCollection request,
        CancellationToken cancellationToken)
    {
        Either<BaseError, Unit> result =
            await mediaCollectionRepository.DeleteSmartCollection(request.SmartCollectionId, cancellationToken);

        foreach (Unit _ in result.RightToSeq())
        {
            searchTargets.SearchTargetsChanged();
            await smartCollectionCache.Refresh(cancellationToken);
        }

        return result;
    }
}
