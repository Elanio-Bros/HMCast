using ErsatzTV.Application.MediaItems;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.Search;

public class SearchArtistsHandler(ISearchRepository searchRepository)
    : IRequestHandler<SearchArtists, List<NamedMediaItemViewModel>>
{
    public async Task<List<NamedMediaItemViewModel>> Handle(SearchArtists request, CancellationToken cancellationToken) =>
        await searchRepository
            .SearchArtists(request.Query, cancellationToken)
            .Map(list => list.Bind(a => ToNamedMediaItem(a)).ToList());

    private static Option<NamedMediaItemViewModel> ToNamedMediaItem(ArtistMetadata artist)
    {
        if (string.IsNullOrWhiteSpace(artist.Title))
        {
            return Option<NamedMediaItemViewModel>.None;
        }

        return new NamedMediaItemViewModel(artist.ArtistId, artist.Title);
    }
}
