using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.Playouts;

public class GetPlayoutWarningsCountHandler(IPlayoutRepository playoutRepository)
    : IRequestHandler<GetPlayoutWarningsCount, int>
{
    public Task<int> Handle(GetPlayoutWarningsCount request, CancellationToken cancellationToken) =>
        playoutRepository.GetWarningsCount(cancellationToken);
}
