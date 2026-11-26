using ErsatzTV.Core.Interfaces.Repositories;
using static ErsatzTV.Application.MediaCollections.Mapper;

namespace ErsatzTV.Application.MediaCollections;

public class GetAllCollectionsHandler(IMediaCollectionRepository mediaCollectionRepository)
    : IRequestHandler<GetAllCollections, List<MediaCollectionViewModel>>
{
    public async Task<List<MediaCollectionViewModel>> Handle(
        GetAllCollections request,
        CancellationToken cancellationToken) =>
        await mediaCollectionRepository
            .GetAllCollections(cancellationToken)
            .Map(list => list.Map(ProjectToViewModel).ToList());
}
