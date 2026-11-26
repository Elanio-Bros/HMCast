using ErsatzTV.Core;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.Resolutions;

public class DeleteCustomResolutionHandler(IResolutionRepository resolutionRepository)
    : IRequestHandler<DeleteCustomResolution, Option<BaseError>>
{
    public Task<Option<BaseError>> Handle(DeleteCustomResolution request, CancellationToken cancellationToken) =>
        resolutionRepository.DeleteCustom(request.ResolutionId, cancellationToken);
}
