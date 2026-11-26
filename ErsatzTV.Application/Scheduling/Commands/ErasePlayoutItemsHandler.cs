using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.Scheduling;

public class ErasePlayoutItemsHandler(IPlayoutRepository playoutRepository)
    : IRequestHandler<ErasePlayoutItems>
{
    public Task Handle(ErasePlayoutItems request, CancellationToken cancellationToken) =>
        playoutRepository.ErasePlayoutItems(request.PlayoutId, cancellationToken);
}
