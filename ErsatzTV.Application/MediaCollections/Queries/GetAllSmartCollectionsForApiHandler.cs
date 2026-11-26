using ErsatzTV.Core.Api.SmartCollections;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using static ErsatzTV.Application.MediaCollections.Mapper;

namespace ErsatzTV.Application.MediaCollections;

public class GetAllSmartCollectionsForApiHandler(IMediaCollectionRepository mediaCollectionRepository)
    : IRequestHandler<GetAllSmartCollectionsForApi, List<SmartCollectionResponseModel>>
{
    public async Task<List<SmartCollectionResponseModel>> Handle(
        GetAllSmartCollectionsForApi request,
        CancellationToken cancellationToken)
    {
        List<SmartCollection> smartCollections =
            await mediaCollectionRepository.GetAllSmartCollections(cancellationToken);
        return smartCollections.Map(ProjectToResponseModel).ToList();
    }
}
