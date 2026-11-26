using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.MediaCollections;

public class AddEpisodeToPlaylistHandler(IMediaCollectionRepository mediaCollectionRepository)
    : IRequestHandler<AddEpisodeToPlaylist, Either<BaseError, Unit>>
{
    public Task<Either<BaseError, Unit>> Handle(
        AddEpisodeToPlaylist request,
        CancellationToken cancellationToken) =>
        mediaCollectionRepository.AddItemToPlaylist<Episode>(
            request.PlaylistId,
            request.EpisodeId,
            CollectionType.Episode,
            "Episode does not exist",
            cancellationToken);
}
