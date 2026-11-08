using System.Text.Json;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Hdhr;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.Channels;

public class GetChannelLineupHandler : IRequestHandler<GetChannelLineup, List<LineupItem>>
{
    private readonly IChannelRepository _channelRepository;
    private readonly IConfigElementRepository _configElementRepository;

    public GetChannelLineupHandler(
        IChannelRepository channelRepository,
        IConfigElementRepository configElementRepository)
    {
        _channelRepository = channelRepository;
        _configElementRepository = configElementRepository;
    }

    public async Task<List<LineupItem>> Handle(GetChannelLineup request, CancellationToken cancellationToken)
    {
        Option<string> maybeFilter = await _configElementRepository.GetValue<string>(
            ConfigElementKey.HDHRChannelIds,
            cancellationToken);

        List<int> configuredChannelIds = null;
        foreach (string json in maybeFilter)
        {
            if (!string.IsNullOrWhiteSpace(json))
            {
                try
                {
                    configuredChannelIds = JsonSerializer.Deserialize<List<int>>(json);
                }
                catch
                {
                    configuredChannelIds = null;
                }
            }
        }

        List<Channel> channels = await _channelRepository.GetAll(cancellationToken);
        IEnumerable<Channel> enabledChannels = channels.Where(c => c.IsEnabled);

        if (configuredChannelIds is { Count: > 0 })
        {
            var channelIdSet = configuredChannelIds.ToHashSet();
            enabledChannels = enabledChannels.Where(c => channelIdSet.Contains(c.Id));
        }

        return enabledChannels
            .Select(c => new LineupItem(request.Scheme, request.Host, c))
            .ToList();
    }
}
