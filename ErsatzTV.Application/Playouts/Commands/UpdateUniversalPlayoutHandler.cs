using System.Threading.Channels;
using ErsatzTV.Application.Channels;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Scheduling;
using ErsatzTV.Core.Scheduling;
using ErsatzTV.Infrastructure.Data;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ErsatzTV.Application.Playouts;

public class UpdateUniversalPlayoutHandler(
    ChannelWriter<IBackgroundServiceRequest> workerChannel,
    IDbContextFactory<TvContext> dbContextFactory)
    : IRequestHandler<UpdateUniversalPlayout, Either<BaseError, Unit>>
{
    public async Task<Either<BaseError, Unit>> Handle(
        UpdateUniversalPlayout request,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        Playout playout = await dbContext.Playouts
            .Include(p => p.CalendarRules)
            .Include(p => p.ProgramSchedule)
            .FirstOrDefaultAsync(p => p.Id == request.PlayoutId, cancellationToken);

        if (playout == null)
        {
            return BaseError.New($"Playout with ID {request.PlayoutId} not found.");
        }

        PlayoutScheduleKind scheduleKind = request.SourceKind switch
        {
            ProgramScheduleSourceKind.Schedule => PlayoutScheduleKind.Classic,
            ProgramScheduleSourceKind.Playlist => PlayoutScheduleKind.Sequential,
            _ => PlayoutScheduleKind.Classic
        };

        int? programScheduleId = request.SourceKind == ProgramScheduleSourceKind.Schedule
            ? request.SourceId
            : null;

        int? sourceId = request.SourceKind == ProgramScheduleSourceKind.Folder
            ? (request.SourceId ?? request.FolderLibraryId)
            : request.SourceId;

        int? folderLibraryId = request.FolderLibraryId ?? (request.SourceKind == ProgramScheduleSourceKind.Folder ? request.SourceId : null);

        if (request.IsEnabled)
        {
            List<Playout> otherActivePlayouts = await dbContext.Playouts
                .AsNoTracking()
                .Include(p => p.ProgramSchedule)
                .Include(p => p.CalendarRules)
                .Where(p => p.ChannelId == playout.ChannelId && p.Id != playout.Id && p.IsEnabled && p.CompletedAt == null)
                .ToListAsync(cancellationToken);

            ProgramSchedule schedule = null;
            if (programScheduleId.HasValue)
            {
                schedule = await dbContext.ProgramSchedules
                    .FirstOrDefaultAsync(ps => ps.Id == programScheduleId.Value, cancellationToken);
            }

            var candidate = new Playout
            {
                Id = playout.Id,
                ChannelId = playout.ChannelId,
                ScheduleKind = scheduleKind,
                ProgramScheduleId = programScheduleId,
                ProgramSchedule = schedule,
                SourceKind = request.SourceKind,
                SourceId = sourceId,
                ScheduleFile = request.ScheduleFile,
                DeliveryMode = request.DeliveryMode,
                PlaybackOrder = request.PlaybackOrder,
                WindowEndBehavior = request.WindowEndBehavior,
                FolderLibraryId = folderLibraryId,
                Folder = request.Folder,
                DailyStartTime = request.SourceKind == ProgramScheduleSourceKind.Schedule ? null : request.DailyStartTime,
                DailyEndTime = request.SourceKind == ProgramScheduleSourceKind.Schedule ? null : request.DailyEndTime,
                DailyRebuildTime = request.DailyRebuildTime,
                CompletedAt = request.CompletedAt,
                DaysToBuild = request.DaysToBuild > 0 ? request.DaysToBuild : 2,
                ScreenLayoutId = request.ScreenLayoutId,
                CalendarMode = request.CalendarMode,
                IsEnabled = true,
                CalendarRules = request.CalendarRules?.Select(r => new PlayoutCalendarRule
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
                }).ToList() ?? new List<PlayoutCalendarRule>()
            };

            Option<PlayoutCollisionResult> collision = PlayoutCollision.Find(candidate, otherActivePlayouts);
            if (collision.IsSome)
            {
                PlayoutCollisionResult conflict = (PlayoutCollisionResult)collision;
                return BaseError.New($"Conflito de agendamento: o playout colide com '{PlayoutCollision.GetPlayoutName(conflict.ConflictingPlayout)}' no canal.");
            }
        }

        playout.ScheduleKind = scheduleKind;
        playout.ProgramScheduleId = programScheduleId;
        playout.SourceKind = request.SourceKind;
        playout.SourceId = sourceId;
        playout.ScheduleFile = request.ScheduleFile;
        playout.DeliveryMode = request.DeliveryMode;
        playout.PlaybackOrder = request.PlaybackOrder;
        playout.WindowEndBehavior = request.WindowEndBehavior;
        playout.FolderLibraryId = folderLibraryId;
        playout.Folder = request.Folder;
        playout.DailyStartTime = request.SourceKind == ProgramScheduleSourceKind.Schedule ? null : request.DailyStartTime;
        playout.DailyEndTime = request.SourceKind == ProgramScheduleSourceKind.Schedule ? null : request.DailyEndTime;
        playout.DailyRebuildTime = request.DailyRebuildTime;
        playout.CompletedAt = request.CompletedAt;
        playout.DaysToBuild = request.DaysToBuild > 0 ? request.DaysToBuild : 2;
        playout.ScreenLayoutId = request.ScreenLayoutId;
        playout.CalendarMode = request.CalendarMode;
        playout.IsEnabled = request.IsEnabled;

        // Atualizar regras de calendário
        dbContext.PlayoutCalendarRules.RemoveRange(playout.CalendarRules);
        playout.CalendarRules = request.CalendarRules?.Select(r => new PlayoutCalendarRule
        {
            PlayoutId = playout.Id,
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
        }).ToList() ?? new List<PlayoutCalendarRule>();

        await dbContext.SaveChangesAsync(cancellationToken);

        if (playout.IsEnabled)
        {
            await workerChannel.WriteAsync(new BuildPlayout(playout.Id, PlayoutBuildMode.Reset), cancellationToken);
        }

        // Reconstruir os outros playouts do mesmo canal (janelas efetivas mudam, T11.7)
        List<int> siblingIds = await dbContext.Playouts
            .AsNoTracking()
            .Where(p => p.ChannelId == playout.ChannelId && p.Id != playout.Id && p.IsEnabled)
            .Select(p => p.Id)
            .ToListAsync(cancellationToken);

        foreach (int siblingId in siblingIds)
        {
            await workerChannel.WriteAsync(new BuildPlayout(siblingId, PlayoutBuildMode.Reset), cancellationToken);
        }

        await workerChannel.WriteAsync(new RefreshChannelList(), cancellationToken);

        return Unit.Default;
    }
}
