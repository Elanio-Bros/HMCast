using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core.Interfaces.Repositories;
using MediatR;

namespace ErsatzTV.Application.Commercials;

public class DeleteCommercialPresetHandler(ICommercialPresetRepository commercialPresetRepository)
    : IRequestHandler<DeleteCommercialPreset>
{
    public Task Handle(DeleteCommercialPreset request, CancellationToken cancellationToken) =>
        commercialPresetRepository.Delete(request.Id, cancellationToken);
}
