using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.MediaCollections;

public class CreatePlaylistHandler(IMediaCollectionRepository mediaCollectionRepository)
    : IRequestHandler<CreatePlaylist, Either<BaseError, PlaylistViewModel>>
{
    public async Task<Either<BaseError, PlaylistViewModel>> Handle(
        CreatePlaylist request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Length > 50)
        {
            return BaseError.New($"Playlist name \"{request.Name}\" is invalid");
        }

        Either<BaseError, Playlist> result =
            await mediaCollectionRepository.CreatePlaylist(request.Name, cancellationToken);

        return result.Map(Mapper.ProjectToViewModel);
    }
}
