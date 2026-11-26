using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using static ErsatzTV.Application.ProgramSchedules.Mapper;

namespace ErsatzTV.Application.ProgramSchedules;

public class
    CopyProgramScheduleHandler(IProgramScheduleRepository programScheduleRepository)
    : IRequestHandler<CopyProgramSchedule, Either<BaseError, ProgramScheduleViewModel>>
{
    public async Task<Either<BaseError, ProgramScheduleViewModel>> Handle(
        CopyProgramSchedule request,
        CancellationToken cancellationToken)
    {
        try
        {
            Validation<BaseError, ProgramSchedule> validation = await Validate(request, cancellationToken);
            return await validation.Apply(p => PerformCopy(p, request, cancellationToken));
        }
        catch (Exception ex)
        {
            return BaseError.New(ex.Message);
        }
    }

    private async Task<ProgramScheduleViewModel> PerformCopy(
        ProgramSchedule schedule,
        CopyProgramSchedule request,
        CancellationToken cancellationToken)
    {
        schedule.Id = 0;
        schedule.Name = request.Name;

        // no playouts, no alternates
        schedule.Playouts = new List<Playout>();
        schedule.ProgramScheduleAlternates = new List<ProgramScheduleAlternate>();

        foreach (ProgramScheduleItem item in schedule.Items)
        {
            item.Id = 0;
            item.ProgramScheduleId = 0;
            item.ProgramSchedule = schedule;
        }

        await programScheduleRepository.Create(schedule, cancellationToken);

        return ProjectToViewModel(schedule);
    }

    private async Task<Validation<BaseError, ProgramSchedule>> Validate(
        CopyProgramSchedule request,
        CancellationToken cancellationToken) =>
        (await ScheduleMustExist(request, cancellationToken), await ValidateName(request, cancellationToken))
        .Apply((programSchedule, _) => programSchedule);

    private Task<Validation<BaseError, ProgramSchedule>> ScheduleMustExist(
        CopyProgramSchedule request,
        CancellationToken cancellationToken) =>
        programScheduleRepository
            .GetByIdWithItems(request.ProgramScheduleId, cancellationToken)
            .Map(o => o.ToValidation<BaseError>("Schedule does not exist."));

    private async Task<Validation<BaseError, string>> ValidateName(
        CopyProgramSchedule request,
        CancellationToken cancellationToken)
    {
        List<string> allNames = await programScheduleRepository.GetAllNames(cancellationToken);

        Validation<BaseError, string> result1 = request.NotEmpty(c => c.Name)
            .Bind(_ => request.NotLongerThan(50)(c => c.Name));

        var result2 = Optional(request.Name)
            .Where(name => !allNames.Contains(name))
            .ToValidation<BaseError>("Schedule name must be unique");

        return (result1, result2).Apply((_, _) => request.Name);
    }
}
