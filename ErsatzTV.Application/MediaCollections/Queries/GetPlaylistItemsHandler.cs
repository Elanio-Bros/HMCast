using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.MediaCollections;

public class GetPlaylistItemsHandler(IMediaCollectionRepository mediaCollectionRepository)
    : IRequestHandler<GetPlaylistItems, List<PlaylistItemViewModel>>
{
    public async Task<List<PlaylistItemViewModel>> Handle(GetPlaylistItems request, CancellationToken cancellationToken)
    {
        List<PlaylistItem> allItems = await mediaCollectionRepository.GetPlaylistItemsForEdit(
            request.PlaylistId,
            cancellationToken);

        return allItems.Map(Mapper.ProjectToViewModel).ToList();
    }
}
