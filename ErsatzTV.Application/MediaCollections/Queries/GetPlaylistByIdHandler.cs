using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.MediaCollections;

public class GetPlaylistByIdHandler(IMediaCollectionRepository mediaCollectionRepository)
    : IRequestHandler<GetPlaylistById, Option<PlaylistViewModel>>
{
    public async Task<Option<PlaylistViewModel>> Handle(GetPlaylistById request, CancellationToken cancellationToken) =>
        await mediaCollectionRepository
            .GetPlaylistById(request.PlaylistId, cancellationToken)
            .MapT(Mapper.ProjectToViewModel);
}
