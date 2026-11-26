using ErsatzTV.Core.Interfaces.Repositories;
using static ErsatzTV.Application.MediaCollections.Mapper;

namespace ErsatzTV.Application.MediaCollections;

public class GetCollectionByIdHandler(IMediaCollectionRepository mediaCollectionRepository) :
    IRequestHandler<GetCollectionById, Option<MediaCollectionViewModel>>
{
    public async Task<Option<MediaCollectionViewModel>> Handle(
        GetCollectionById request,
        CancellationToken cancellationToken) =>
        await mediaCollectionRepository
            .GetCollectionById(request.Id, cancellationToken)
            .MapT(ProjectToViewModel);
}
