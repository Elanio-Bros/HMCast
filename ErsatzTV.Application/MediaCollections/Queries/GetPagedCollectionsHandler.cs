using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.MediaCollections;

public class GetPagedCollectionsHandler(IMediaCollectionRepository mediaCollectionRepository)
    : IRequestHandler<GetPagedCollections, PagedMediaCollectionsViewModel>
{
    public async Task<PagedMediaCollectionsViewModel> Handle(
        GetPagedCollections request,
        CancellationToken cancellationToken)
    {
        (int count, List<CollectionPageRow> rawPage) = await mediaCollectionRepository.GetPagedCollections(
            request.Query,
            request.PageNum,
            request.PageSize,
            cancellationToken);

        List<MediaCollectionViewModel> page = rawPage
            .Select(x => new MediaCollectionViewModel(
                CollectionType.Collection,
                x.Id,
                x.Name,
                x.UseCustomPlaybackOrder,
                MediaItemState.Normal,
                x.ItemCount))
            .ToList();

        return new PagedMediaCollectionsViewModel(count, page);
    }
}
