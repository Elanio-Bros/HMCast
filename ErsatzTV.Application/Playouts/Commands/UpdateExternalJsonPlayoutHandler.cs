using System.Threading.Channels;
using ErsatzTV.Application.Channels;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.Playouts;

public class UpdateExternalJsonPlayoutHandler(
    IPlayoutRepository playoutRepository,
    ChannelWriter<IBackgroundServiceRequest> workerChannel)
    : IRequestHandler<UpdateExternalJsonPlayout, Either<BaseError, PlayoutNameViewModel>>
{
    public async Task<Either<BaseError, PlayoutNameViewModel>> Handle(
        UpdateExternalJsonPlayout request,
        CancellationToken cancellationToken)
    {
        Validation<BaseError, Playout> validation = await Validate(request, cancellationToken);
        return await validation.Apply(playout => ApplyUpdateRequest(request, playout, cancellationToken));
    }

    private async Task<PlayoutNameViewModel> ApplyUpdateRequest(
        UpdateExternalJsonPlayout request,
        Playout playout,
        CancellationToken cancellationToken)
    {
        playout.ScheduleFile = request.ScheduleFile;

        if (await playoutRepository.UpdateScheduleFile(playout.Id, request.ScheduleFile, cancellationToken))
        {
            await workerChannel.WriteAsync(new RefreshChannelData(playout.Channel.Number), cancellationToken);
        }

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
        UpdateExternalJsonPlayout request,
        CancellationToken cancellationToken) =>
        PlayoutMustExist(request, cancellationToken);

    private Task<Validation<BaseError, Playout>> PlayoutMustExist(
        UpdateExternalJsonPlayout updatePlayout,
        CancellationToken cancellationToken) =>
        playoutRepository.GetByIdWithChannelAndSchedule(updatePlayout.PlayoutId, cancellationToken)
            .Map(o => o.ToValidation<BaseError>("Playout does not exist."));
}
