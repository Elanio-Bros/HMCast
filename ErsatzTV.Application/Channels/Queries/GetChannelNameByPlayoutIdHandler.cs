using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.Channels;

public class GetChannelNameByPlayoutIdHandler(IPlayoutRepository playoutRepository)
    : IRequestHandler<GetChannelNameByPlayoutId, Option<string>>
{
    public async Task<Option<string>> Handle(GetChannelNameByPlayoutId request, CancellationToken cancellationToken)
    {
        return await playoutRepository.GetByIdWithChannel(request.PlayoutId, cancellationToken)
            .MapT(p => p.Channel.Name);
    }
}
