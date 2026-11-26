using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.Playouts;

public class UpdatePlayoutHandler(IPlayoutRepository playoutRepository)
    : IRequestHandler<UpdatePlayout, Either<BaseError, PlayoutNameViewModel>>
{
    public async Task<Either<BaseError, PlayoutNameViewModel>> Handle(
        UpdatePlayout request,
        CancellationToken cancellationToken)
    {
        Validation<BaseError, Playout> validation = await Validate(request, cancellationToken);
        return await validation.Apply(playout => ApplyUpdateRequest(request, playout, cancellationToken));
    }

    private async Task<PlayoutNameViewModel> ApplyUpdateRequest(
        UpdatePlayout request,
        Playout playout,
        CancellationToken cancellationToken)
    {
        playout.DailyRebuildTime = null;

        foreach (TimeSpan dailyRebuildTime in request.DailyRebuildTime)
        {
            playout.DailyRebuildTime = dailyRebuildTime;
        }

        await playoutRepository.UpdateDailyRebuildTime(playout.Id, playout.DailyRebuildTime, cancellationToken);

        return new PlayoutNameViewModel(
            playout.Id,
            playout.ScheduleKind,
            playout.Channel.Name,
            playout.Channel.Number,
            playout.Channel.PlayoutMode,
            playout.ProgramSchedule?.Name ?? string.Empty,
            playout.ScheduleFile,
            playout.DailyRebuildTime,
            playout.BuildStatus,
            ChannelId: playout.ChannelId);
    }

    private Task<Validation<BaseError, Playout>> Validate(
        UpdatePlayout request,
        CancellationToken cancellationToken) =>
        PlayoutMustExist(request, cancellationToken);

    private Task<Validation<BaseError, Playout>> PlayoutMustExist(
        UpdatePlayout updatePlayout,
        CancellationToken cancellationToken) =>
        playoutRepository.GetByIdWithChannelAndSchedule(updatePlayout.PlayoutId, cancellationToken)
            .Map(o => o.ToValidation<BaseError>("Playout does not exist."));
}
