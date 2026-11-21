using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Iptv;

namespace ErsatzTV.Application.Channels;

public class GetChannelPlaylistHandler(IChannelRepository channelRepository)
    : IRequestHandler<GetChannelPlaylist, ChannelPlaylist>
{
    public Task<ChannelPlaylist> Handle(GetChannelPlaylist request, CancellationToken cancellationToken) =>
        channelRepository.GetAll(cancellationToken)
            .Map(channels => channels.Filter(c => c.IsEnabled).ToList())
            .Map(channels => new ChannelPlaylist(
                request.Scheme,
                request.Host,
                request.BaseUrl,
                channels,
                request.Mode,
                request.UserAgent,
                request.AccessToken));
}
