using ErsatzTV.Core.Interfaces.Repositories;
using static ErsatzTV.Application.Channels.Mapper;

namespace ErsatzTV.Application.Channels;

public class GetChannelByPlayoutIdHandler(IPlayoutRepository playoutRepository)
    : IRequestHandler<GetChannelByPlayoutId, Option<ChannelViewModel>>
{
    public async Task<Option<ChannelViewModel>> Handle(
        GetChannelByPlayoutId request,
        CancellationToken cancellationToken)
    {
        return await playoutRepository.GetByIdWithChannel(request.PlayoutId, cancellationToken)
            .MapT(p => ProjectToViewModel(p.Channel, 1));
    }
}
