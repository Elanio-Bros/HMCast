using ErsatzTV.Application.MediaItems;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using static ErsatzTV.Application.MediaItems.Mapper;

namespace ErsatzTV.Application.Artists;

public class GetAllArtistsHandler(IArtistRepository artistRepository)
    : IRequestHandler<GetAllArtists, List<NamedMediaItemViewModel>>
{
    public async Task<List<NamedMediaItemViewModel>> Handle(
        GetAllArtists request,
        CancellationToken cancellationToken)
    {
        List<Artist> allArtists = await artistRepository.GetAllArtists(cancellationToken);

        return allArtists.Bind(a => ProjectArtist(a)).ToList();
    }

    private static Option<NamedMediaItemViewModel> ProjectArtist(Artist a)
    {
        foreach (ArtistMetadata metadata in a.ArtistMetadata.HeadOrNone())
        {
            if (!string.IsNullOrWhiteSpace(metadata.Title))
            {
                return ProjectToViewModel(a);
            }
        }

        return None;
    }
}
