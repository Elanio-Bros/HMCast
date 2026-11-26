using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.Artworks;

public class GetArtworkHandler(IArtworkRepository artworkRepository)
    : IRequestHandler<GetArtwork, Either<BaseError, Artwork>>
{
    public async Task<Either<BaseError, Artwork>> Handle(
        GetArtwork request,
        CancellationToken cancellationToken)
    {
        try
        {
            Option<Artwork> artwork = await artworkRepository
                .GetArtwork(request.Id, cancellationToken)
                .MapT(Project);

            return artwork.ToEither(BaseError.New("Artwork not found"));
        }
        catch (Exception ex)
        {
            return BaseError.New(ex.ToString());
        }
    }

    private static Artwork Project(Artwork artwork) =>
        new()
        {
            Id = artwork.Id,
            Path = artwork.Path,
            ArtworkKind = artwork.ArtworkKind
        };
}
