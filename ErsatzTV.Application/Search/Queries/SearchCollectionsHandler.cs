using ErsatzTV.Application.MediaCollections;
using ErsatzTV.Core.Interfaces.Repositories;
using static ErsatzTV.Application.MediaCollections.Mapper;

namespace ErsatzTV.Application.Search;

public class SearchCollectionsHandler(ISearchRepository searchRepository)
    : IRequestHandler<SearchCollections, List<MediaCollectionViewModel>>
{
    public async Task<List<MediaCollectionViewModel>> Handle(
        SearchCollections request,
        CancellationToken cancellationToken) =>
        await searchRepository
            .SearchCollections(request.Query, cancellationToken)
            .Map(list => list.Map(ProjectToViewModel).ToList());
}
