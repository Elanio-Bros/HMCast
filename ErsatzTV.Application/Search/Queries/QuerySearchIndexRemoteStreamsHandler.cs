using ErsatzTV.Application.MediaCards;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Search;
using ErsatzTV.Core.Search;
using static ErsatzTV.Application.MediaCards.Mapper;

namespace ErsatzTV.Application.Search;

public class QuerySearchIndexRemoteStreamsHandler(
    ISearchIndex searchIndex,
    ISearchRepository searchRepository)
    : IRequestHandler<QuerySearchIndexRemoteStreams, RemoteStreamCardResultsViewModel>
{
    public async Task<RemoteStreamCardResultsViewModel> Handle(
        QuerySearchIndexRemoteStreams request,
        CancellationToken cancellationToken)
    {
        SearchResult searchResult = await searchIndex.Search(
            request.Query,
            string.Empty,
            (request.PageNumber - 1) * request.PageSize,
            request.PageSize,
            cancellationToken);

        var ids = searchResult.Items.Map(i => i.Id).ToHashSet();
        List<RemoteStreamCardViewModel> items = await searchRepository
            .GetRemoteStreamMetadataByIdsForCards(ids, cancellationToken)
            .Map(list => list.Map(ProjectToViewModel).ToList());

        return new RemoteStreamCardResultsViewModel(searchResult.TotalCount, items, searchResult.PageMap);
    }
}
