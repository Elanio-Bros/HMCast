using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.MediaCollections;

public class UpdatePlaylistHandler(IMediaCollectionRepository mediaCollectionRepository)
    : IRequestHandler<UpdatePlaylist, Either<BaseError, PlaylistViewModel>>
{
    public async Task<Either<BaseError, PlaylistViewModel>> Handle(
        UpdatePlaylist request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Length > 50)
        {
            return BaseError.New($"Playlist name \"{request.Name}\" is invalid");
        }

        Either<BaseError, Playlist> result = await mediaCollectionRepository.UpdatePlaylist(
            request.PlaylistId,
            request.Name,
            cancellationToken);

        return result.Map(Mapper.ProjectToViewModel);
    }
}
