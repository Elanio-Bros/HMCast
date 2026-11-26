using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using static ErsatzTV.Application.MediaCollections.Mapper;

namespace ErsatzTV.Application.MediaCollections;

public class GetPagedSmartCollectionsHandler(IMediaCollectionRepository mediaCollectionRepository)
    : IRequestHandler<GetPagedSmartCollections, PagedSmartCollectionsViewModel>
{
    public async Task<PagedSmartCollectionsViewModel> Handle(
        GetPagedSmartCollections request,
        CancellationToken cancellationToken)
    {
        (int count, List<SmartCollection> rawPage) = await mediaCollectionRepository.GetPagedSmartCollections(
            request.Query,
            request.PageNum,
            request.PageSize,
            cancellationToken);

        List<SmartCollectionViewModel> page = rawPage.Map(ProjectToViewModel).ToList();

        return new PagedSmartCollectionsViewModel(count, page);
    }
}
