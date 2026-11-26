using System.Threading.Channels;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Scheduling;

namespace ErsatzTV.Application.ProgramSchedules;

public class UpdateProgramScheduleHandler(
    IProgramScheduleRepository programScheduleRepository,
    ChannelWriter<IBackgroundServiceRequest> channel)
    : IRequestHandler<UpdateProgramSchedule, Either<BaseError, UpdateProgramScheduleResult>>
{
    public async Task<Either<BaseError, UpdateProgramScheduleResult>> Handle(
        UpdateProgramSchedule request,
        CancellationToken cancellationToken)
    {
        Validation<BaseError, ProgramSchedule> validation = await Validate(request, cancellationToken);
        return await validation.Apply(ps => ApplyUpdateRequest(ps, request, cancellationToken));
    }

    private async Task<UpdateProgramScheduleResult> ApplyUpdateRequest(
        ProgramSchedule programSchedule,
        UpdateProgramSchedule request,
        CancellationToken cancellationToken)
    {
        // we need to refresh playouts if the playback order or keep multi-episodes has been modified
        bool needToRefreshPlayout =
            programSchedule.KeepMultiPartEpisodesTogether != request.KeepMultiPartEpisodesTogether ||
            programSchedule.TreatCollectionsAsShows != request.TreatCollectionsAsShows ||
            programSchedule.ShuffleScheduleItems != request.ShuffleScheduleItems ||
            programSchedule.RandomStartPoint != request.RandomStartPoint ||
            programSchedule.FixedStartTimeBehavior != request.FixedStartTimeBehavior;

        programSchedule.Name = request.Name;
        programSchedule.KeepMultiPartEpisodesTogether = request.KeepMultiPartEpisodesTogether;
        programSchedule.TreatCollectionsAsShows = programSchedule.KeepMultiPartEpisodesTogether &&
                                                  request.TreatCollectionsAsShows;
        programSchedule.ShuffleScheduleItems = request.ShuffleScheduleItems;
        programSchedule.RandomStartPoint = request.RandomStartPoint;
        programSchedule.FixedStartTimeBehavior = request.FixedStartTimeBehavior;

        await programScheduleRepository.Update(programSchedule, cancellationToken);

        if (needToRefreshPlayout)
        {
            List<int> playoutIds =
                await programScheduleRepository.GetPlayoutIdsByScheduleId(programSchedule.Id, cancellationToken);

            foreach (int playoutId in playoutIds)
            {
                await channel.WriteAsync(new BuildPlayout(playoutId, PlayoutBuildMode.Refresh), cancellationToken);
            }
        }

        return new UpdateProgramScheduleResult(programSchedule.Id);
    }

    private async Task<Validation<BaseError, ProgramSchedule>> Validate(
        UpdateProgramSchedule request,
        CancellationToken cancellationToken) =>
        (await ProgramScheduleMustExist(request, cancellationToken), await ValidateName(request, cancellationToken))
        .Apply((programSchedule, _) => programSchedule);

    private Task<Validation<BaseError, ProgramSchedule>> ProgramScheduleMustExist(
        UpdateProgramSchedule request,
        CancellationToken cancellationToken) =>
        programScheduleRepository
            .GetById(request.ProgramScheduleId, cancellationToken)
            .Map(o => o.ToValidation<BaseError>("Schedule does not exist"));

    private async Task<Validation<BaseError, string>> ValidateName(
        UpdateProgramSchedule request,
        CancellationToken cancellationToken)
    {
        Validation<BaseError, string> result1 = request.NotEmpty(c => c.Name)
            .Bind(_ => request.NotLongerThan(50)(c => c.Name));

        bool duplicateName = await programScheduleRepository.ExistsByName(
            request.Name,
            request.ProgramScheduleId,
            cancellationToken);

        Validation<BaseError, Unit> result2 = duplicateName
            ? Fail<BaseError, Unit>("Schedule name must be unique")
            : Success<BaseError, Unit>(Unit.Default);

        return (result1, result2).Apply((_, _) => request.Name);
    }
}
