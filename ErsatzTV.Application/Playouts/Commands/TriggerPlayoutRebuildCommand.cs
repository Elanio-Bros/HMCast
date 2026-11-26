using System.Threading.Channels;
using ErsatzTV.Core.Scheduling;

namespace ErsatzTV.Application.Playouts;

public record TriggerPlayoutRebuildCommand(int PlayoutId) : IRequest<Unit>;

public class TriggerPlayoutRebuildCommandHandler(ChannelWriter<IBackgroundServiceRequest> workerChannel)
    : IRequestHandler<TriggerPlayoutRebuildCommand, Unit>
{
    public async Task<Unit> Handle(TriggerPlayoutRebuildCommand request, CancellationToken cancellationToken)
    {
        await workerChannel.WriteAsync(new BuildPlayout(request.PlayoutId, PlayoutBuildMode.Reset), cancellationToken);
        return Unit.Default;
    }
}
