using ErsatzTV.Application.MediaCards;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Search;
using ErsatzTV.Core.Search;
using static ErsatzTV.Application.MediaCards.Mapper;

namespace ErsatzTV.Application.Search;

public class QuerySearchIndexArtistsHandler(
    ISearchIndex searchIndex,
    ISearchRepository searchRepository)
    : IRequestHandler<QuerySearchIndexArtists, ArtistCardResultsViewModel>
{
    public async Task<ArtistCardResultsViewModel> Handle(
        QuerySearchIndexArtists request,
        CancellationToken cancellationToken)
    {
        SearchResult searchResult = await searchIndex.Search(
            request.Query,
            string.Empty,
            (request.PageNumber - 1) * request.PageSize,
            request.PageSize,
            cancellationToken);

        var ids = searchResult.Items.Map(i => i.Id).ToHashSet();
        List<ArtistCardViewModel> items = await searchRepository
            .GetArtistMetadataByIdsForCards(ids, cancellationToken)
            .Map(list => list.Map(ProjectToViewModel).ToList());

        return new ArtistCardResultsViewModel(searchResult.TotalCount, items, searchResult.PageMap);
    }
}
