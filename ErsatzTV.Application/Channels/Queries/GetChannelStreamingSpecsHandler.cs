using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.Channels;

public class GetChannelStreamingSpecsHandler(IChannelRepository channelRepository)
    : IRequestHandler<GetChannelStreamingSpecs, Option<ChannelStreamingSpecsViewModel>>
{
    public async Task<Option<ChannelStreamingSpecsViewModel>> Handle(
        GetChannelStreamingSpecs request,
        CancellationToken cancellationToken)
    {
        Option<Channel> maybeChannel = await channelRepository
            .GetByNumberWithProfile(request.ChannelNumber, cancellationToken);

        return maybeChannel.Map(Mapper.ProjectToSpecsViewModel);
    }
}
