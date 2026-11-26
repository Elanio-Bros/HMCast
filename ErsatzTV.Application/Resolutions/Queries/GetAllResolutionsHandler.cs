using ErsatzTV.Core.Interfaces.Repositories;
using static ErsatzTV.Application.Resolutions.Mapper;

namespace ErsatzTV.Application.Resolutions;

public class GetAllResolutionsHandler(IResolutionRepository resolutionRepository)
    : IRequestHandler<GetAllResolutions, List<ResolutionViewModel>>
{
    public async Task<List<ResolutionViewModel>> Handle(
        GetAllResolutions request,
        CancellationToken cancellationToken) =>
        await resolutionRepository.GetAll(cancellationToken)
            .Map(list => list.OrderBy(r => r.Width).ThenBy(r => r.Height).Map(ProjectToViewModel).ToList());
}
