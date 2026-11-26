using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.Playouts;

public class GetPlayoutByIdHandler(IPlayoutRepository playoutRepository)
    : IRequestHandler<GetPlayoutById, Option<PlayoutNameViewModel>>
{
    public Task<Option<PlayoutNameViewModel>> Handle(
        GetPlayoutById request,
        CancellationToken cancellationToken) =>
        playoutRepository
            .GetByIdWithChannelAndSchedule(request.PlayoutId, cancellationToken)
            .MapT(p => new PlayoutNameViewModel(
                p.Id,
                p.ScheduleKind,
                p.Channel.Name,
                p.Channel.Number,
                p.Channel.PlayoutMode,
                p.ProgramScheduleId == null ? string.Empty : p.ProgramSchedule.Name,
                p.ScheduleFile,
                p.DailyRebuildTime,
                p.BuildStatus,
                ChannelId: p.ChannelId));
}
