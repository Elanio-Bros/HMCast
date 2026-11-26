using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Scheduling;
using static ErsatzTV.Application.Playouts.Mapper;

namespace ErsatzTV.Application.Playouts;

public class GetPlayoutAlternateSchedulesHandler(IPlayoutRepository playoutRepository) :
    IRequestHandler<GetPlayoutAlternateSchedules, List<PlayoutAlternateScheduleViewModel>>
{
    public async Task<List<PlayoutAlternateScheduleViewModel>> Handle(
        GetPlayoutAlternateSchedules request,
        CancellationToken cancellationToken)
    {
        List<ProgramScheduleAlternate> alternates =
            await playoutRepository.GetAlternateSchedules(request.PlayoutId, cancellationToken);

        List<PlayoutAlternateScheduleViewModel> result = alternates.Map(ProjectToViewModel).ToList();

        Option<ProgramSchedule> maybeDefaultSchedule =
            await playoutRepository.GetDefaultProgramSchedule(request.PlayoutId, cancellationToken);

        foreach (ProgramSchedule defaultSchedule in maybeDefaultSchedule)
        {
            var psa = new ProgramScheduleAlternate
            {
                Id = -1,
                PlayoutId = request.PlayoutId,
                ProgramScheduleId = defaultSchedule.Id,
                ProgramSchedule = defaultSchedule,
                Index = result.Map(i => i.Index).DefaultIfEmpty().Max() + 1,
                DaysOfMonth = AlternateScheduleSelector.AllDaysOfMonth(),
                DaysOfWeek = AlternateScheduleSelector.AllDaysOfWeek(),
                MonthsOfYear = AlternateScheduleSelector.AllMonthsOfYear(),
                LimitToDateRange = false,
                StartMonth = 1,
                StartDay = 1,
                StartYear = null,
                EndMonth = 12,
                EndDay = 31,
                EndYear = null
            };

            result.Add(ProjectToViewModel(psa));
        }

        return result;
    }
}
