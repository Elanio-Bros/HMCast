using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.Playouts;

public class GetPlayoutIdByChannelNumberHandler(IPlayoutRepository playoutRepository)
    : IRequestHandler<GetPlayoutIdByChannelNumber, Option<int>>
{
    public Task<Option<int>> Handle(GetPlayoutIdByChannelNumber request, CancellationToken cancellationToken) =>
        playoutRepository.GetIdByChannelNumber(request.ChannelNumber, cancellationToken);
}
