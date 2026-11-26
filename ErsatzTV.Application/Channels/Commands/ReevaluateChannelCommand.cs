using ErsatzTV.Core.Interfaces.FFmpeg;

namespace ErsatzTV.Application.Channels;

public record ReevaluateChannelCommand(string ChannelNumber) : IRequest<Unit>;

public class ReevaluateChannelCommandHandler(IFFmpegSegmenterService segmenterService)
    : IRequestHandler<ReevaluateChannelCommand, Unit>
{
    public async Task<Unit> Handle(ReevaluateChannelCommand request, CancellationToken cancellationToken)
    {
        await segmenterService.ReevaluateChannel(request.ChannelNumber, cancellationToken);
        return Unit.Default;
    }
}
