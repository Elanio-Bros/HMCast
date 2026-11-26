using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.MediaCollections;

public class AddSeasonToPlaylistHandler(IMediaCollectionRepository mediaCollectionRepository)
    : IRequestHandler<AddSeasonToPlaylist, Either<BaseError, Unit>>
{
    public Task<Either<BaseError, Unit>> Handle(
        AddSeasonToPlaylist request,
        CancellationToken cancellationToken) =>
        mediaCollectionRepository.AddItemToPlaylist<Season>(
            request.PlaylistId,
            request.SeasonId,
            CollectionType.TelevisionSeason,
            "Season does not exist",
            cancellationToken);
}
