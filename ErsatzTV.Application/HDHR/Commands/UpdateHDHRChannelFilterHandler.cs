using System.Text.Json;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.HDHR;

public class UpdateHDHRChannelFilterHandler : IRequestHandler<UpdateHDHRChannelFilter, Either<BaseError, Unit>>
{
    private readonly IConfigElementRepository _configElementRepository;

    public UpdateHDHRChannelFilterHandler(IConfigElementRepository configElementRepository) =>
        _configElementRepository = configElementRepository;

    public async Task<Either<BaseError, Unit>> Handle(
        UpdateHDHRChannelFilter request,
        CancellationToken cancellationToken)
    {
        string json = JsonSerializer.Serialize(request.ChannelIds ?? new List<int>());
        await _configElementRepository.Upsert(
            ConfigElementKey.HDHRChannelIds,
            json,
            cancellationToken);

        return Unit.Default;
    }
}
