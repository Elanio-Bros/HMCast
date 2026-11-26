using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.Playouts;

public class GetPlayoutModeByChannelNumberHandler(IChannelRepository channelRepository)
    : IRequestHandler<GetPlayoutModeByChannelNumber, Option<PlayoutModeViewModel>>
{
    public Task<Option<PlayoutModeViewModel>> Handle(
        GetPlayoutModeByChannelNumber request,
        CancellationToken cancellationToken) =>
        channelRepository
            .GetByNumberWithPlayouts(request.ChannelNumber, cancellationToken)
            .Map(Mapper.ProjectToModeViewModel);
}
