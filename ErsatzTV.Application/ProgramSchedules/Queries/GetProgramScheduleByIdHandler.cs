using ErsatzTV.Core.Interfaces.Repositories;
using static ErsatzTV.Application.ProgramSchedules.Mapper;

namespace ErsatzTV.Application.ProgramSchedules;

public class GetProgramScheduleByIdHandler(IProgramScheduleRepository programScheduleRepository) :
    IRequestHandler<GetProgramScheduleById, Option<ProgramScheduleViewModel>>
{
    public Task<Option<ProgramScheduleViewModel>> Handle(
        GetProgramScheduleById request,
        CancellationToken cancellationToken) =>
        programScheduleRepository
            .GetById(request.Id, cancellationToken)
            .MapT(ProjectToViewModel);
}
