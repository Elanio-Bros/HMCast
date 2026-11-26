using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.MediaCollections;

public class AddMovieToPlaylistHandler(IMediaCollectionRepository mediaCollectionRepository)
    : IRequestHandler<AddMovieToPlaylist, Either<BaseError, Unit>>
{
    public Task<Either<BaseError, Unit>> Handle(
        AddMovieToPlaylist request,
        CancellationToken cancellationToken) =>
        mediaCollectionRepository.AddItemToPlaylist<Movie>(
            request.PlaylistId,
            request.MovieId,
            CollectionType.Movie,
            "Movie does not exist",
            cancellationToken);
}
