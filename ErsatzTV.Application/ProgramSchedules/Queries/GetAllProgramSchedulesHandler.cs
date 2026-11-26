using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using static ErsatzTV.Application.ProgramSchedules.Mapper;

namespace ErsatzTV.Application.ProgramSchedules;

public class GetAllProgramSchedulesHandler(IProgramScheduleRepository programScheduleRepository)
    : IRequestHandler<GetAllProgramSchedules, List<ProgramScheduleViewModel>>
{
    public async Task<List<ProgramScheduleViewModel>> Handle(
        GetAllProgramSchedules request,
        CancellationToken cancellationToken)
    {
        List<ProgramSchedule> schedules = await programScheduleRepository.GetAll(cancellationToken);
        return schedules.Map(ProjectToViewModel).ToList();
    }
}
