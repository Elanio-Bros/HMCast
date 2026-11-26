using ErsatzTV.Application.Artworks;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using MediatR;

namespace ErsatzTV.Application.Channels.Queries;

public class GetBroadcastDashboardHandler(IChannelRepository channelRepository)
    : IRequestHandler<GetBroadcastDashboard, BroadcastDashboardModel>
{
    public async Task<BroadcastDashboardModel> Handle(
        GetBroadcastDashboard request,
        CancellationToken cancellationToken)
    {
        DateTime utcNow = DateTime.UtcNow;
        BroadcastDashboardData data = await channelRepository.GetBroadcastDashboardData(utcNow, cancellationToken);

        var channelItems = new List<BroadcastDashboardChannelItem>();

        foreach (BroadcastDashboardChannelData item in data.Channels)
        {
            Channel channel = item.Channel;
            PlayoutItem currentItem = item.CurrentItem;
            PlayoutItem nextItem = item.NextItem;
            ArtworkContentTypeModel logo = Mapper.ProjectToViewModel(channel, channel.Playouts.Count).Logo;

            bool isOnAir = channel.IsEnabled && currentItem != null;
            string currentItemTitle = currentItem != null
                ? Playouts.Mapper.GetDisplayTitle(currentItem.MediaItem, currentItem.ChapterTitle)
                : string.Empty;

            string nextItemTitle = nextItem != null
                ? Playouts.Mapper.GetDisplayTitle(nextItem.MediaItem, nextItem.ChapterTitle)
                : string.Empty;

            double progressPercentage = 0.0;
            if (currentItem != null)
            {
                double totalSec = (currentItem.Finish - currentItem.Start).TotalSeconds;
                if (totalSec > 0)
                {
                    double elapsedSec = (utcNow - currentItem.Start).TotalSeconds;
                    progressPercentage = Math.Clamp(Math.Round((elapsedSec / totalSec) * 100.0, 1), 0.0, 100.0);
                }
            }

            channelItems.Add(new BroadcastDashboardChannelItem(
                channel.Id,
                channel.Number,
                channel.Name,
                logo,
                channel.Mode,
                channel.IdleBehavior,
                channel.IsEnabled,
                isOnAir,
                currentItemTitle,
                nextItemTitle,
                progressPercentage,
                currentItem?.StartOffset,
                currentItem?.FinishOffset
            ));
        }

        return new BroadcastDashboardModel(
            data.ActiveChannels,
            data.TotalChannels,
            data.ActivePlayouts,
            data.PreCacheChannels,
            data.TotalLibraryHours,
            channelItems
        );
    }
}
