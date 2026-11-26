using ErsatzTV.Core.Interfaces.Repositories;
using static ErsatzTV.Application.MediaCollections.Mapper;

namespace ErsatzTV.Application.MediaCollections;

public class GetAllSmartCollectionsHandler(IMediaCollectionRepository mediaCollectionRepository)
    : IRequestHandler<GetAllSmartCollections, List<SmartCollectionViewModel>>
{
    public async Task<List<SmartCollectionViewModel>> Handle(
        GetAllSmartCollections request,
        CancellationToken cancellationToken) =>
        await mediaCollectionRepository
            .GetAllSmartCollections(cancellationToken)
            .Map(list => list.Map(ProjectToViewModel).ToList());
}
