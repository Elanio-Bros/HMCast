using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.ProgramSchedules;

public class CreateProgramScheduleHandler(IProgramScheduleRepository programScheduleRepository) :
    IRequestHandler<CreateProgramSchedule, Either<BaseError, CreateProgramScheduleResult>>
{
    public async Task<Either<BaseError, CreateProgramScheduleResult>> Handle(
        CreateProgramSchedule request,
        CancellationToken cancellationToken)
    {
        Validation<BaseError, ProgramSchedule> validation = await Validate(request, cancellationToken);
        return await validation.Apply(ps => PersistProgramSchedule(ps, cancellationToken));
    }

    private async Task<CreateProgramScheduleResult> PersistProgramSchedule(
        ProgramSchedule programSchedule,
        CancellationToken cancellationToken)
    {
        int id = await programScheduleRepository.Create(programSchedule, cancellationToken);
        return new CreateProgramScheduleResult(id);
    }

    private Task<Validation<BaseError, ProgramSchedule>> Validate(
        CreateProgramSchedule request,
        CancellationToken cancellationToken) =>
        ValidateName(request, cancellationToken).MapT(name =>
        {
            bool keepMultiPartEpisodesTogether = request.KeepMultiPartEpisodesTogether;
            return new ProgramSchedule
            {
                Name = name,
                KeepMultiPartEpisodesTogether = keepMultiPartEpisodesTogether,
                TreatCollectionsAsShows = keepMultiPartEpisodesTogether && request.TreatCollectionsAsShows,
                ShuffleScheduleItems = request.ShuffleScheduleItems,
                RandomStartPoint = request.RandomStartPoint,
                FixedStartTimeBehavior = request.FixedStartTimeBehavior
            };
        });

    private async Task<Validation<BaseError, string>> ValidateName(
        CreateProgramSchedule createProgramSchedule,
        CancellationToken cancellationToken)
    {
        Validation<BaseError, string> result1 = createProgramSchedule.NotEmpty(c => c.Name)
            .Bind(_ => createProgramSchedule.NotLongerThan(50)(c => c.Name));

        bool duplicateName = await programScheduleRepository.ExistsByName(
            createProgramSchedule.Name,
            null,
            cancellationToken);

        Validation<BaseError, Unit> result2 = duplicateName
            ? Fail<BaseError, Unit>("Schedule name must be unique")
            : Success<BaseError, Unit>(Unit.Default);

        return (result1, result2).Apply((_, _) => createProgramSchedule.Name);
    }
}
