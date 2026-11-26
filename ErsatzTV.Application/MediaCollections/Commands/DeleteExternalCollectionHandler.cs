using ErsatzTV.Core;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Search;
using MediatR;

namespace ErsatzTV.Application.MediaCollections;

public class DeleteExternalCollectionHandler(
    IMediaCollectionRepository mediaCollectionRepository,
    ISearchTargets searchTargets)
    : IRequestHandler<DeleteExternalCollection, Either<BaseError, Unit>>
{
    public async Task<Either<BaseError, Unit>> Handle(
        DeleteExternalCollection request,
        CancellationToken cancellationToken)
    {
        Either<BaseError, Unit> result = await mediaCollectionRepository.DeleteExternalCollection(
            request.ExternalCollectionId,
            cancellationToken);

        foreach (Unit _ in result.RightToSeq())
        {
            searchTargets.SearchTargetsChanged();
        }

        return result;
    }
}
