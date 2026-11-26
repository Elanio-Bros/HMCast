using ErsatzTV.Core.Interfaces.Search;
using ErsatzTV.Core.Search;

namespace ErsatzTV.Application.Search;

public class QuerySearchIndexAllItemsHandler(ISearchIndex searchIndex)
    : IRequestHandler<QuerySearchIndexAllItems, SearchResultAllItemsViewModel>
{
    public async Task<SearchResultAllItemsViewModel> Handle(
        QuerySearchIndexAllItems request,
        CancellationToken cancellationToken) =>
        new(
            await GetIds(SearchIndexConstants.MovieType, request.Query, cancellationToken),
            await GetIds(SearchIndexConstants.ShowType, request.Query, cancellationToken),
            await GetIds(SearchIndexConstants.SeasonType, request.Query, cancellationToken),
            await GetIds(SearchIndexConstants.EpisodeType, request.Query, cancellationToken),
            await GetIds(SearchIndexConstants.ArtistType, request.Query, cancellationToken),
            await GetIds(SearchIndexConstants.MusicVideoType, request.Query, cancellationToken),
            await GetIds(SearchIndexConstants.OtherVideoType, request.Query, cancellationToken),
            await GetIds(SearchIndexConstants.SongType, request.Query, cancellationToken),
            await GetIds(SearchIndexConstants.ImageType, request.Query, cancellationToken),
            await GetIds(SearchIndexConstants.RemoteStreamType, request.Query, cancellationToken));

    private async Task<List<int>> GetIds(string type, string query, CancellationToken cancellationToken) =>
        (await searchIndex.Search($"type:{type} AND ({query})", string.Empty, 0, 0, cancellationToken)).Items
        .Map(i => i.Id)
        .ToList();
}
