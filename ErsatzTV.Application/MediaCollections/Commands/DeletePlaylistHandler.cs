using ErsatzTV.Core;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.MediaCollections;

public class DeletePlaylistHandler(IMediaCollectionRepository mediaCollectionRepository)
    : IRequestHandler<DeletePlaylist, Option<BaseError>>
{
    public Task<Option<BaseError>> Handle(DeletePlaylist request, CancellationToken cancellationToken) =>
        mediaCollectionRepository.DeletePlaylist(request.PlaylistId, cancellationToken);
}
