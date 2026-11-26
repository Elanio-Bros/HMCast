using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.Playouts;

public class GetUniversalPlayoutByIdHandler(IPlayoutRepository playoutRepository)
    : IRequestHandler<GetUniversalPlayoutById, Option<UniversalPlayoutViewModel>>
{
    public async Task<Option<UniversalPlayoutViewModel>> Handle(
        GetUniversalPlayoutById request,
        CancellationToken cancellationToken)
    {
        Option<Playout> maybePlayout =
            await playoutRepository.GetByIdWithChannelAndCalendarRules(request.PlayoutId, cancellationToken);

        foreach (Playout playout in maybePlayout)
        {
            var calendarRules = playout.CalendarRules.OrderBy(r => r.Index).Select(r => new PlayoutCalendarRuleDto
            {
                Index = r.Index,
                DaysOfWeek = r.DaysOfWeek,
                StartDate = r.StartDate,
                EndDate = r.EndDate,
                RecurringStartMonth = r.RecurringStartMonth,
                RecurringStartDay = r.RecurringStartDay,
                RecurringEndMonth = r.RecurringEndMonth,
                RecurringEndDay = r.RecurringEndDay,
                DailyStartTime = r.DailyStartTime,
                DailyEndTime = r.DailyEndTime
            }).ToList();

            int? sourceId = playout.SourceId ?? playout.ProgramScheduleId;
            if (!sourceId.HasValue && playout.SourceKind == ProgramScheduleSourceKind.Folder)
            {
                sourceId = playout.FolderLibraryId;
            }

            int? folderLibraryId = playout.FolderLibraryId;
            if (!folderLibraryId.HasValue && playout.SourceKind == ProgramScheduleSourceKind.Folder)
            {
                folderLibraryId = playout.SourceId;
            }

            return new UniversalPlayoutViewModel(
                playout.Id,
                playout.ChannelId,
                playout.Channel?.Name ?? string.Empty,
                playout.Channel?.Number ?? string.Empty,
                playout.SourceKind,
                sourceId,
                playout.ScheduleFile,
                playout.DeliveryMode,
                playout.DaysToBuild,
                playout.ScreenLayoutId,
                playout.CalendarMode,
                calendarRules,
                playout.IsEnabled,
                playout.PlaybackOrder,
                playout.WindowEndBehavior,
                folderLibraryId,
                playout.Folder,
                playout.DailyStartTime,
                playout.DailyEndTime,
                playout.CompletedAt,
                playout.DailyRebuildTime);
        }

        return Option<UniversalPlayoutViewModel>.None;
    }
}
