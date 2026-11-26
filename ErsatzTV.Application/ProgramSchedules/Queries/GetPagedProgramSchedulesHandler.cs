using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using static ErsatzTV.Application.ProgramSchedules.Mapper;

namespace ErsatzTV.Application.ProgramSchedules;

public class GetPagedProgramSchedulesHandler(IProgramScheduleRepository programScheduleRepository)
    : IRequestHandler<GetPagedProgramSchedules, PagedProgramSchedulesViewModel>
{
    public async Task<PagedProgramSchedulesViewModel> Handle(
        GetPagedProgramSchedules request,
        CancellationToken cancellationToken)
    {
        (int count, List<ProgramSchedule> items) = await programScheduleRepository.GetPaged(
            request.Query,
            request.PageNum,
            request.PageSize,
            cancellationToken);

        List<ProgramScheduleViewModel> page = items.Map(ProjectToViewModel).ToList();

        return new PagedProgramSchedulesViewModel(count, page);
    }
}
