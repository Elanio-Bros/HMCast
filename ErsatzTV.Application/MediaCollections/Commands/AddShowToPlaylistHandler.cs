using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.MediaCollections;

public class AddShowToPlaylistHandler(IMediaCollectionRepository mediaCollectionRepository)
    : IRequestHandler<AddShowToPlaylist, Either<BaseError, Unit>>
{
    public Task<Either<BaseError, Unit>> Handle(
        AddShowToPlaylist request,
        CancellationToken cancellationToken) =>
        mediaCollectionRepository.AddItemToPlaylist<Show>(
            request.PlaylistId,
            request.ShowId,
            CollectionType.TelevisionShow,
            "Show does not exist",
            cancellationToken);
}
