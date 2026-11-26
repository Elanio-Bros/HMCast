using ErsatzTV.Core.Interfaces.Repositories;
using MediatR;

namespace ErsatzTV.Application.MediaCollections;

public class GetAllPlaylistsHandler(IMediaCollectionRepository mediaCollectionRepository)
    : IRequestHandler<GetAllPlaylists, List<PlaylistViewModel>>
{
    public async Task<List<PlaylistViewModel>> Handle(
        GetAllPlaylists request,
        CancellationToken cancellationToken) =>
        await mediaCollectionRepository
            .GetAllPlaylists(cancellationToken)
            .Map(items => items.Map(Mapper.ProjectToViewModel).ToList());
}
