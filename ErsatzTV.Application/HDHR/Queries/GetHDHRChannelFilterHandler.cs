using System.Text.Json;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.HDHR;

public class GetHDHRChannelFilterHandler : IRequestHandler<GetHDHRChannelFilter, List<int>>
{
    private readonly IConfigElementRepository _configElementRepository;

    public GetHDHRChannelFilterHandler(IConfigElementRepository configElementRepository) =>
        _configElementRepository = configElementRepository;

    public async Task<List<int>> Handle(GetHDHRChannelFilter request, CancellationToken cancellationToken)
    {
        Option<string> maybeJson = await _configElementRepository.GetValue<string>(
            ConfigElementKey.HDHRChannelIds,
            cancellationToken);

        return maybeJson.Match(
            json =>
            {
                if (string.IsNullOrWhiteSpace(json))
                {
                    return new List<int>();
                }

                try
                {
                    return JsonSerializer.Deserialize<List<int>>(json) ?? new List<int>();
                }
                catch
                {
                    return new List<int>();
                }
            },
            () => new List<int>());
    }
}
