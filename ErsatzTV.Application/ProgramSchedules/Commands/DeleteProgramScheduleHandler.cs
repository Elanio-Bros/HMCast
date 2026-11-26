using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.ProgramSchedules;

public class DeleteProgramScheduleHandler(IProgramScheduleRepository programScheduleRepository)
    : IRequestHandler<DeleteProgramSchedule, Either<BaseError, Unit>>
{
    public async Task<Either<BaseError, Unit>> Handle(
        DeleteProgramSchedule request,
        CancellationToken cancellationToken)
    {
        Validation<BaseError, ProgramSchedule> validation = await ProgramScheduleMustExist(
            request,
            cancellationToken);
        return await validation.Apply(ps => DoDeletion(ps, cancellationToken));
    }

    private async Task<Unit> DoDeletion(ProgramSchedule programSchedule, CancellationToken cancellationToken)
    {
        await programScheduleRepository.Delete(programSchedule.Id, cancellationToken);
        return Unit.Default;
    }

    private Task<Validation<BaseError, ProgramSchedule>> ProgramScheduleMustExist(
        DeleteProgramSchedule request,
        CancellationToken cancellationToken) =>
        programScheduleRepository
            .GetById(request.ProgramScheduleId, cancellationToken)
            .Map(o => o.ToValidation<BaseError>($"ProgramSchedule {request.ProgramScheduleId} does not exist."));
}
