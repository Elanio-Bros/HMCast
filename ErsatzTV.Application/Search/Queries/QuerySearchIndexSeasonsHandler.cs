using ErsatzTV.Application.MediaCards;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Search;
using ErsatzTV.Core.Search;
using static ErsatzTV.Application.MediaCards.Mapper;

namespace ErsatzTV.Application.Search;

public class
    QuerySearchIndexSeasonsHandler(
        ISearchIndex searchIndex,
        ISearchRepository searchRepository,
        IMediaSourceRepository mediaSourceRepository)
    : IRequestHandler<QuerySearchIndexSeasons, TelevisionSeasonCardResultsViewModel>
{
    public async Task<TelevisionSeasonCardResultsViewModel> Handle(
        QuerySearchIndexSeasons request,
        CancellationToken cancellationToken)
    {
        SearchResult searchResult = await searchIndex.Search(
            request.Query,
            string.Empty,
            (request.PageNumber - 1) * request.PageSize,
            request.PageSize,
            cancellationToken);

        Option<JellyfinMediaSource> maybeJellyfin = await mediaSourceRepository
            .GetAllJellyfin(cancellationToken)
            .Map(list => list.HeadOrNone());
        Option<EmbyMediaSource> maybeEmby = await mediaSourceRepository
            .GetAllEmby(cancellationToken)
            .Map(list => list.HeadOrNone());

        var ids = searchResult.Items.Map(i => i.Id).ToHashSet();
        List<TelevisionSeasonCardViewModel> items = await searchRepository
            .GetSeasonMetadataByIdsForCards(ids, cancellationToken)
            .Map(list => list
                .OrderBy(s => s.Season.Show.ShowMetadata.HeadOrNone().Match(sm => sm.SortTitle, () => string.Empty))
                .ThenBy(s => s.Season.SeasonNumber)
                .ToList())
            .Map(list => list.Map(s => ProjectToViewModel(s, maybeJellyfin, maybeEmby)).ToList());

        return new TelevisionSeasonCardResultsViewModel(searchResult.TotalCount, items, searchResult.PageMap);
    }
}
