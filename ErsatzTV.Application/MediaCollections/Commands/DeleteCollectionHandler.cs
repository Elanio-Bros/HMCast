using ErsatzTV.Core;
using ErsatzTV.Core.Interfaces.Metadata;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Search;

namespace ErsatzTV.Application.MediaCollections;

public class DeleteCollectionHandler(
    ISearchTargets searchTargets,
    IMediaCollectionRepository mediaCollectionRepository,
    ISearchRepository searchRepository,
    IFallbackMetadataProvider fallbackMetadataProvider,
    ILanguageCodeService languageCodeService,
    ISearchIndex searchIndex)
    : IRequestHandler<DeleteCollection, Either<BaseError, Unit>>
{
    public async Task<Either<BaseError, Unit>> Handle(
        DeleteCollection request,
        CancellationToken cancellationToken)
    {
        Either<BaseError, List<int>> result =
            await mediaCollectionRepository.DeleteCollection(request.CollectionId, cancellationToken);

        foreach (List<int> itemIds in result.RightToSeq())
        {
            await searchIndex.RebuildItems(
                searchRepository,
                fallbackMetadataProvider,
                languageCodeService,
                itemIds,
                cancellationToken);
            searchIndex.Commit();
            searchTargets.SearchTargetsChanged();
        }

        return result.Map(_ => Unit.Default);
    }
}
