using System.Threading.Channels;
using ErsatzTV.Application.Channels;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Scheduling;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Scheduling;
using Channel = ErsatzTV.Core.Domain.Channel;

namespace ErsatzTV.Application.Playouts;

public class CreateUniversalPlayoutHandler(
    ChannelWriter<IBackgroundServiceRequest> workerChannel,
    IPlayoutRepository playoutRepository,
    IChannelRepository channelRepository,
    IProgramScheduleRepository programScheduleRepository)
    : IRequestHandler<CreateUniversalPlayout, Either<BaseError, CreatePlayoutResponse>>
{
    public async Task<Either<BaseError, CreatePlayoutResponse>> Handle(
        CreateUniversalPlayout request,
        CancellationToken cancellationToken)
    {
        Option<Channel> maybeChannel = await channelRepository.GetChannel(request.ChannelId);
        if (maybeChannel.IsNone)
        {
            return BaseError.New($"Channel with ID {request.ChannelId} not found.");
        }

        Channel channel = (Channel)maybeChannel;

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

        var playout = new Playout
        {
            ChannelId = channel.Id,
            ScheduleKind = scheduleKind,
            ProgramScheduleId = programScheduleId,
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
            IsEnabled = request.IsEnabled,
            PlayoutMode = channel.PlayoutMode,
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

        if (playout.IsEnabled)
        {
            if (programScheduleId.HasValue)
            {
                Option<ProgramSchedule> maybeSchedule =
                    await programScheduleRepository.GetById(programScheduleId.Value, cancellationToken);
                foreach (ProgramSchedule schedule in maybeSchedule)
                {
                    playout.ProgramSchedule = schedule;
                }
            }

            List<Playout> existingActivePlayouts = await playoutRepository.GetActivePlayoutsByChannelId(
                channel.Id,
                null,
                cancellationToken);

            Option<PlayoutCollisionResult> collision = PlayoutCollision.Find(playout, existingActivePlayouts);
            if (collision.IsSome)
            {
                PlayoutCollisionResult conflict = (PlayoutCollisionResult)collision;
                return BaseError.New($"Conflito de agendamento: o playout colide com '{PlayoutCollision.GetPlayoutName(conflict.ConflictingPlayout)}' no canal {channel.Name}.");
            }

            // Evitar tentar re-inserir ProgramSchedule existente ao salvar o novo Playout
            playout.ProgramSchedule = null;
        }

        await playoutRepository.Create(playout, cancellationToken);

        if (playout.IsEnabled)
        {
            await workerChannel.WriteAsync(new BuildPlayout(playout.Id, PlayoutBuildMode.Reset), cancellationToken);
        }

        // Reconstruir os outros playouts do mesmo canal (janelas efetivas mudam, T11.7)
        List<int> siblingIds = await playoutRepository.GetEnabledSiblingPlayoutIds(
            channel.Id,
            playout.Id,
            cancellationToken);

        foreach (int siblingId in siblingIds)
        {
            await workerChannel.WriteAsync(new BuildPlayout(siblingId, PlayoutBuildMode.Reset), cancellationToken);
        }

        await workerChannel.WriteAsync(new RefreshChannelList(), cancellationToken);

        return new CreatePlayoutResponse(playout.Id);
    }
}
