using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.Scheduling;

public class ErasePlayoutHistoryHandler(IPlayoutRepository playoutRepository)
    : IRequestHandler<ErasePlayoutHistory>
{
    public Task Handle(ErasePlayoutHistory request, CancellationToken cancellationToken) =>
        playoutRepository.ErasePlayoutHistory(request.PlayoutId, cancellationToken);
}
