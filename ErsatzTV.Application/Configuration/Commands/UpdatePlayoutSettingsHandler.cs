using System.Threading.Channels;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Scheduling;

namespace ErsatzTV.Application.Configuration;

public class UpdatePlayoutSettingsHandler : IRequestHandler<UpdatePlayoutSettings, Either<BaseError, Unit>>
{
    private readonly IConfigElementRepository _configElementRepository;
    private readonly IPlayoutRepository _playoutRepository;
    private readonly ChannelWriter<IBackgroundServiceRequest> _workerChannel;

    public UpdatePlayoutSettingsHandler(
        IConfigElementRepository configElementRepository,
        IPlayoutRepository playoutRepository,
        ChannelWriter<IBackgroundServiceRequest> workerChannel)
    {
        _configElementRepository = configElementRepository;
        _playoutRepository = playoutRepository;
        _workerChannel = workerChannel;
    }

    public async Task<Either<BaseError, Unit>> Handle(
        UpdatePlayoutSettings request,
        CancellationToken cancellationToken)
    {
        Validation<BaseError, Unit> validation = await Validate(request);
        return await validation.Apply<Unit, Unit>(_ => ApplyUpdate(
            request.PlayoutSettings,
            cancellationToken));
    }

    private async Task<Unit> ApplyUpdate(
        PlayoutSettingsViewModel playoutSettings,
        CancellationToken cancellationToken)
    {
        await _configElementRepository.Upsert(
            ConfigElementKey.PlayoutDaysToBuild,
            playoutSettings.DaysToBuild,
            cancellationToken);

        await _configElementRepository.Upsert(
            ConfigElementKey.PlayoutSkipMissingItems,
            playoutSettings.SkipMissingItems,
            cancellationToken);

        await _configElementRepository.Upsert(
            ConfigElementKey.PlayoutScriptedScheduleTimeoutSeconds,
            playoutSettings.ScriptedScheduleTimeoutSeconds,
            cancellationToken);

        // continue all playouts to proper number of days
        foreach (int playoutId in await _playoutRepository.GetAllPlayoutIdsOrderedByChannelNumber(cancellationToken))
        {
            await _workerChannel.WriteAsync(new BuildPlayout(playoutId, PlayoutBuildMode.Continue), cancellationToken);
        }

        return Unit.Default;
    }

    private static Task<Validation<BaseError, Unit>> Validate(UpdatePlayoutSettings request) =>
        Optional(request.PlayoutSettings.DaysToBuild)
            .Where(days => days > 0)
            .Map(_ => Unit.Default)
            .ToValidation<BaseError>("Days to build must be greater than zero")
            .AsTask();
}
