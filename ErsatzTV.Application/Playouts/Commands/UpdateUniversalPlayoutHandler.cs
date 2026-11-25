using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using ErsatzTV.Application.Channels;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Scheduling;
using ErsatzTV.Core.Interfaces.FFmpeg;
using ErsatzTV.Core.Interfaces.Streaming;
using ErsatzTV.Core.Notifications;
using ErsatzTV.Core.Scheduling;
using ErsatzTV.Infrastructure.Data;
using LanguageExt;
using MediatR;
using Microsoft.EntityFrameworkCore;
using ErsatzTV.Core.FFmpeg;

namespace ErsatzTV.Application.Playouts;

public class UpdateUniversalPlayoutHandler :
    IRequestHandler<UpdateUniversalPlayout, Either<BaseError, Unit>>
{
    private readonly ChannelWriter<IBackgroundServiceRequest> _workerChannel;
    private readonly IDbContextFactory<TvContext> _dbContextFactory;
    private readonly IFFmpegSegmenterService _ffmpegSegmenterService;
    private readonly IChannelStreamingReevaluator _channelStreamingReevaluator;
    private readonly IMediator _mediator;

    public UpdateUniversalPlayoutHandler(
        ChannelWriter<IBackgroundServiceRequest> workerChannel,
        IDbContextFactory<TvContext> dbContextFactory,
        IFFmpegSegmenterService ffmpegSegmenterService = null,
        IMediator mediator = null,
        IChannelStreamingReevaluator channelStreamingReevaluator = null)
    {
        _workerChannel = workerChannel;
        _dbContextFactory = dbContextFactory;
        _ffmpegSegmenterService = ffmpegSegmenterService;
        _mediator = mediator;
        _channelStreamingReevaluator = channelStreamingReevaluator;
    }

    public async Task<Either<BaseError, Unit>> Handle(
        UpdateUniversalPlayout request,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        Playout playout = await dbContext.Playouts
            .Include(p => p.CalendarRules)
            .Include(p => p.ProgramSchedule)
            .FirstOrDefaultAsync(p => p.Id == request.PlayoutId, cancellationToken);

        if (playout == null)
        {
            return BaseError.New($"Playout with ID {request.PlayoutId} not found.");
        }

        int oldChannelId = playout.ChannelId;
        int targetChannelId = request.ChannelId ?? oldChannelId;
        bool channelChanged = targetChannelId != oldChannelId;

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
                .Where(p => p.ChannelId == targetChannelId && p.Id != playout.Id && p.IsEnabled && p.CompletedAt == null)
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
                ChannelId = targetChannelId,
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

        if (channelChanged)
        {
            playout.Anchor = null;
            playout.OnDemandCheckpoint = null;

            await dbContext.PlayoutItems
                .Where(pi => pi.PlayoutId == playout.Id)
                .ExecuteDeleteAsync(cancellationToken);

            await dbContext.PlayoutGaps
                .Where(pg => pg.PlayoutId == playout.Id)
                .ExecuteDeleteAsync(cancellationToken);

            await dbContext.PlayoutProgramScheduleItemAnchors
                .Where(a => a.PlayoutId == playout.Id)
                .ExecuteDeleteAsync(cancellationToken);

            await dbContext.PlayoutHistory
                .Where(ph => ph.PlayoutId == playout.Id)
                .ExecuteDeleteAsync(cancellationToken);

            await dbContext.PlayoutBuildStatus
                .Where(pb => pb.PlayoutId == playout.Id)
                .ExecuteDeleteAsync(cancellationToken);

            playout.ChannelId = targetChannelId;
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
            await _workerChannel.WriteAsync(new BuildPlayout(playout.Id, PlayoutBuildMode.Reset), cancellationToken);
        }

        if (channelChanged)
        {
            // Reconstruir os irmãos dos DOIS canais:
            // Buscar irmãos ativos do canal antigo (oldChannelId)
            List<int> oldSiblingIds = await dbContext.Playouts
                .AsNoTracking()
                .Where(p => p.ChannelId == oldChannelId && p.Id != playout.Id && p.IsEnabled)
                .Select(p => p.Id)
                .ToListAsync(cancellationToken);

            foreach (int siblingId in oldSiblingIds)
            {
                await _workerChannel.WriteAsync(new BuildPlayout(siblingId, PlayoutBuildMode.Reset), cancellationToken);
            }

            // Buscar irmãos ativos do canal novo (targetChannelId) exceto o próprio playout
            List<int> newSiblingIds = await dbContext.Playouts
                .AsNoTracking()
                .Where(p => p.ChannelId == targetChannelId && p.Id != playout.Id && p.IsEnabled)
                .Select(p => p.Id)
                .ToListAsync(cancellationToken);

            foreach (int siblingId in newSiblingIds)
            {
                await _workerChannel.WriteAsync(new BuildPlayout(siblingId, PlayoutBuildMode.Reset), cancellationToken);
            }

            await _workerChannel.WriteAsync(new RefreshChannelList(), cancellationToken);
        }
        else
        {
            // Reconstruir os outros playouts do mesmo canal (janelas efetivas mudam, T11.7)
            List<int> siblingIds = await dbContext.Playouts
                .AsNoTracking()
                .Where(p => p.ChannelId == playout.ChannelId && p.Id != playout.Id && p.IsEnabled)
                .Select(p => p.Id)
                .ToListAsync(cancellationToken);

            foreach (int siblingId in siblingIds)
            {
                await _workerChannel.WriteAsync(new BuildPlayout(siblingId, PlayoutBuildMode.Reset), cancellationToken);
            }

            await _workerChannel.WriteAsync(new RefreshChannelList(), cancellationToken);
        }

        // Notificar streaming dos canais afetados (T11.18)
        if (_ffmpegSegmenterService != null)
        {
            var channelIdsToNotify = new System.Collections.Generic.HashSet<int> { targetChannelId };
            if (channelChanged)
            {
                channelIdsToNotify.Add(oldChannelId);
            }

            List<string> channelNumbers = await dbContext.Channels
                .AsNoTracking()
                .Where(c => channelIdsToNotify.Contains(c.Id))
                .Select(c => c.Number)
                .ToListAsync(cancellationToken);

            foreach (string number in channelNumbers)
            {
                _ffmpegSegmenterService.PlayoutUpdated(number);
                await _workerChannel.WriteAsync(new SyncNextPlayout(number), cancellationToken);

                if (_channelStreamingReevaluator != null)
                {
                    await _channelStreamingReevaluator.ReevaluateChannelIfNeeded(number, cancellationToken);
                }
            }
        }

        // Notificar UI sem F5
        if (_mediator != null)
        {
            await _mediator.Publish(new PlayoutUpdatedNotification(playout.Id, false), cancellationToken);
        }

        return Unit.Default;
    }
}
