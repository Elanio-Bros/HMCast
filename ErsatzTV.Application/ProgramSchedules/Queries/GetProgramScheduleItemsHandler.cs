using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using static ErsatzTV.Application.ProgramSchedules.Mapper;

namespace ErsatzTV.Application.ProgramSchedules;

public class GetProgramScheduleItemsHandler(IProgramScheduleRepository programScheduleRepository) :
    IRequestHandler<GetProgramScheduleItems, List<ProgramScheduleItemViewModel>>
{
    public async Task<List<ProgramScheduleItemViewModel>> Handle(
        GetProgramScheduleItems request,
        CancellationToken cancellationToken)
    {
        Option<ProgramSchedule> maybeProgramSchedule =
            await programScheduleRepository.GetById(request.Id, cancellationToken);

        List<ProgramScheduleItem> items =
            await programScheduleRepository.GetItemsWithDetails(request.Id, cancellationToken);

        return items.Map(ProjectToViewModel)
            .Map(psi => EnforceProperties(maybeProgramSchedule, psi))
            .ToList();
    }

    // shuffled schedule items supports a limited set of property values
    private static ProgramScheduleItemViewModel EnforceProperties(
        Option<ProgramSchedule> maybeProgramSchedule,
        ProgramScheduleItemViewModel item)
    {
        foreach (ProgramSchedule programSchedule in maybeProgramSchedule)
        {
            if (programSchedule.ShuffleScheduleItems)
            {
                item = item with { StartType = StartType.Dynamic };
                if (item.Count is null)
                {
                    item = item with { Count = 1 };
                }
            }

            if (item.PlaybackOrder is PlaybackOrder.ShuffleInOrder)
            {
                item = item with { FillWithGroupMode = FillWithGroupMode.None };
            }

            if (item.CollectionType is CollectionType.Playlist)
            {
                item = item with { PlaybackOrder = PlaybackOrder.None };
            }
        }

        return item;
    }
}
