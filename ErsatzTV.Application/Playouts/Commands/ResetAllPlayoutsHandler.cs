using System.Threading.Channels;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Locking;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Scheduling;

namespace ErsatzTV.Application.Playouts;

public class ResetAllPlayoutsHandler(
    IEntityLocker locker,
    ChannelWriter<IBackgroundServiceRequest> channel,
    IPlayoutRepository playoutRepository)
    : IRequestHandler<ResetAllPlayouts>
{
    public async Task Handle(ResetAllPlayouts request, CancellationToken cancellationToken)
    {
        foreach (Playout playout in await playoutRepository.GetAll(cancellationToken))
        {
            switch (playout.ScheduleKind)
            {
                case PlayoutScheduleKind.Classic:
                    if (!locker.IsPlayoutLocked(playout.Id))
                    {
                        await channel.WriteAsync(
                            new BuildPlayout(playout.Id, PlayoutBuildMode.Refresh),
                            cancellationToken);
                    }

                    break;
                case PlayoutScheduleKind.Sequential:
                case PlayoutScheduleKind.Scripted:
                    if (!locker.IsPlayoutLocked(playout.Id))
                    {
                        await channel.WriteAsync(
                            new BuildPlayout(playout.Id, PlayoutBuildMode.Reset),
                            cancellationToken);
                    }

                    break;
                case PlayoutScheduleKind.ExternalJson:
                case PlayoutScheduleKind.None:
                default:
                    // external json cannot be reset
                    continue;
            }
        }
    }
}
