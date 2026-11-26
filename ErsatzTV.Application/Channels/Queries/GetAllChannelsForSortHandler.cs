using System.Globalization;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.Channels;

public class GetAllChannelsForSortHandler(IChannelRepository channelRepository)
    : IRequestHandler<GetAllChannelsForSort, List<ChannelSortViewModel>>
{
    public async Task<List<ChannelSortViewModel>> Handle(
        GetAllChannelsForSort request,
        CancellationToken cancellationToken)
    {
        return await channelRepository.GetAll(cancellationToken)
            .Map(list => list.Map(ProjectToSortViewModel)
                .OrderBy(c => decimal.Parse(c.Number, CultureInfo.InvariantCulture)).ToList());
    }

    private static ChannelSortViewModel ProjectToSortViewModel(Channel channel)
        => new()
        {
            Id = channel.Id,
            Number = channel.Number,
            Name = channel.Name,
            OriginalNumber = channel.Number
        };
}
