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
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Streaming;
using ErsatzTV.Core.Notifications;
using ErsatzTV.Core.Scheduling;
using LanguageExt;
using MediatR;

namespace ErsatzTV.Application.Playouts;

public class UpdateUniversalPlayoutHandler(
    ChannelWriter<IBackgroundServiceRequest> workerChannel,
    IPlayoutRepository playoutRepository,
    IChannelRepository channelRepository,
    IProgramScheduleRepository programScheduleRepository,
    IFFmpegSegmenterService ffmpegSegmenterService = null,
    IMediator mediator = null,
    IChannelStreamingReevaluator channelStreamingReevaluator = null)
    : IRequestHandler<UpdateUniversalPlayout, Either<BaseError, Unit>>
{
    public async Task<Either<BaseError, Unit>> Handle(
        UpdateUniversalPlayout request,
        CancellationToken cancellationToken)
    {
        Option<Playout> maybePlayout =
            await playoutRepository.GetByIdWithCalendarRulesAndSchedule(request.PlayoutId, cancellationToken);

        if (maybePlayout.IsNone)
        {
            return BaseError.New($"Playout with ID {request.PlayoutId} not found.");
        }

        Playout playout = (Playout)maybePlayout;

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
            List<Playout> otherActivePlayouts = await playoutRepository.GetActivePlayoutsByChannelId(
                targetChannelId,
                playout.Id,
                cancellationToken);

            ProgramSchedule schedule = null;
            if (programScheduleId.HasValue)
            {
                Option<ProgramSchedule> maybeSchedule =
                    await programScheduleRepository.GetById(programScheduleId.Value, cancellationToken);
                foreach (ProgramSchedule s in maybeSchedule)
                {
                    schedule = s;
                }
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

            await playoutRepository.ClearPlayoutDataForChannelChange(playout.Id, cancellationToken);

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

        List<PlayoutCalendarRule> calendarRules = request.CalendarRules?.Select(r => new PlayoutCalendarRule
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

        await playoutRepository.UpdateUniversalPlayout(playout, calendarRules, cancellationToken);

        if (playout.IsEnabled)
        {
            await workerChannel.WriteAsync(new BuildPlayout(playout.Id, PlayoutBuildMode.Reset), cancellationToken);
        }

        if (channelChanged)
        {
            // Reconstruir os irmãos dos DOIS canais:
            // Buscar irmãos ativos do canal antigo (oldChannelId)
            List<int> oldSiblingIds = await playoutRepository.GetEnabledSiblingPlayoutIds(
                oldChannelId,
                playout.Id,
                cancellationToken);

            foreach (int siblingId in oldSiblingIds)
            {
                await workerChannel.WriteAsync(new BuildPlayout(siblingId, PlayoutBuildMode.Reset), cancellationToken);
            }

            // Buscar irmãos ativos do canal novo (targetChannelId) exceto o próprio playout
            List<int> newSiblingIds = await playoutRepository.GetEnabledSiblingPlayoutIds(
                targetChannelId,
                playout.Id,
                cancellationToken);

            foreach (int siblingId in newSiblingIds)
            {
                await workerChannel.WriteAsync(new BuildPlayout(siblingId, PlayoutBuildMode.Reset), cancellationToken);
            }

            await workerChannel.WriteAsync(new RefreshChannelList(), cancellationToken);
        }
        else
        {
            // Reconstruir os outros playouts do mesmo canal (janelas efetivas mudam, T11.7)
            List<int> siblingIds = await playoutRepository.GetEnabledSiblingPlayoutIds(
                playout.ChannelId,
                playout.Id,
                cancellationToken);

            foreach (int siblingId in siblingIds)
            {
                await workerChannel.WriteAsync(new BuildPlayout(siblingId, PlayoutBuildMode.Reset), cancellationToken);
            }

            await workerChannel.WriteAsync(new RefreshChannelList(), cancellationToken);
        }

        // Notificar streaming dos canais afetados (T11.18)
        if (ffmpegSegmenterService != null)
        {
            var channelIdsToNotify = new System.Collections.Generic.HashSet<int> { targetChannelId };
            if (channelChanged)
            {
                channelIdsToNotify.Add(oldChannelId);
            }

            List<string> channelNumbers =
                await channelRepository.GetNumbersByIds(channelIdsToNotify, cancellationToken);

            foreach (string number in channelNumbers)
            {
                ffmpegSegmenterService.PlayoutUpdated(number);
                await workerChannel.WriteAsync(new SyncNextPlayout(number), cancellationToken);

                if (channelStreamingReevaluator != null)
                {
                    await channelStreamingReevaluator.ReevaluateChannelIfNeeded(number, cancellationToken);
                }
            }
        }

        // Notificar UI sem F5
        if (mediator != null)
        {
            await mediator.Publish(new PlayoutUpdatedNotification(playout.Id, false), cancellationToken);
        }

        return Unit.Default;
    }
}
