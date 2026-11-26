using ErsatzTV.Core.Interfaces.Repositories;
using static ErsatzTV.Application.MediaCollections.Mapper;

namespace ErsatzTV.Application.MediaCollections;

public class GetSmartCollectionByIdHandler(IMediaCollectionRepository mediaCollectionRepository) :
    IRequestHandler<GetSmartCollectionById, Option<SmartCollectionViewModel>>
{
    public async Task<Option<SmartCollectionViewModel>> Handle(
        GetSmartCollectionById request,
        CancellationToken cancellationToken) =>
        await mediaCollectionRepository
            .GetSmartCollectionById(request.Id, cancellationToken)
            .MapT(ProjectToViewModel);
}
