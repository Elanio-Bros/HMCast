using ErsatzTV.Application.MediaCollections;
using ErsatzTV.Core.Interfaces.Repositories;
using static ErsatzTV.Application.MediaCollections.Mapper;

namespace ErsatzTV.Application.Search;

public class SearchSmartCollectionsHandler(ISearchRepository searchRepository)
    : IRequestHandler<SearchSmartCollections, List<SmartCollectionViewModel>>
{
    public async Task<List<SmartCollectionViewModel>> Handle(
        SearchSmartCollections request,
        CancellationToken cancellationToken) =>
        await searchRepository
            .SearchSmartCollections(request.Query, cancellationToken)
            .Map(list => list.Map(ProjectToViewModel).ToList());
}
