using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.Channels;

public class GetSlugSecondsByChannelNumberHandler(IChannelRepository channelRepository)
    : IRequestHandler<GetSlugSecondsByChannelNumber, Option<double>>
{
    public async Task<Option<double>> Handle(GetSlugSecondsByChannelNumber request, CancellationToken cancellationToken)
    {
        Option<Channel> maybeChannel = await channelRepository
            .GetByNumberWithMirror(request.ChannelNumber, cancellationToken);
        return maybeChannel.Bind(c => Optional(c.SlugSeconds));
    }
}
