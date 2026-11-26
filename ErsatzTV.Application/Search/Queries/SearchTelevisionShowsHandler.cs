using System.Collections.Immutable;
using System.Globalization;
using ErsatzTV.Application.MediaItems;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Search;
using ErsatzTV.Core.Search;

namespace ErsatzTV.Application.Search;

public class SearchTelevisionShowsHandler(
    ISearchIndex searchIndex,
    ISearchRepository searchRepository)
    : SearchUsingSearchIndexHandler(searchIndex),
        IRequestHandler<SearchTelevisionShows, List<NamedMediaItemViewModel>>
{
    public async Task<List<NamedMediaItemViewModel>> Handle(
        SearchTelevisionShows request,
        CancellationToken cancellationToken)
    {
        ImmutableHashSet<int> ids = await Search(SearchIndexConstants.ShowType, request.Query, cancellationToken);

        return await searchRepository
            .GetShowMetadataByIds(ids, cancellationToken)
            .Map(list => list.Map(ToNamedMediaItem).ToList());
    }

    private static NamedMediaItemViewModel ToNamedMediaItem(ShowMetadata show) =>
        new(
            show.ShowId,
            $"{show.Title} ({(show.Year.HasValue ? show.Year.Value.ToString(CultureInfo.InvariantCulture) : "???")})");
}
