using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.Resolutions;

public class GetResolutionByNameHandler(IResolutionRepository resolutionRepository)
    : IRequestHandler<GetResolutionByName, Option<ResolutionViewModel>>
{
    public async Task<Option<ResolutionViewModel>> Handle(
        GetResolutionByName request,
        CancellationToken cancellationToken) =>
        await resolutionRepository.GetByName(request.Name, cancellationToken)
            .MapT(Mapper.ProjectToViewModel);
}
