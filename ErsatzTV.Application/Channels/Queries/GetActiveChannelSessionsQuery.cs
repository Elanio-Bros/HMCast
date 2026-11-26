using ErsatzTV.Core.Interfaces.FFmpeg;

namespace ErsatzTV.Application.Channels;

public record GetActiveChannelSessionsQuery(IReadOnlyCollection<string> ChannelNumbers)
    : IRequest<System.Collections.Generic.HashSet<string>>;

public class GetActiveChannelSessionsQueryHandler(IFFmpegSegmenterService segmenterService)
    : IRequestHandler<GetActiveChannelSessionsQuery, System.Collections.Generic.HashSet<string>>
{
    public Task<System.Collections.Generic.HashSet<string>> Handle(
        GetActiveChannelSessionsQuery request,
        CancellationToken cancellationToken)
    {
        var active = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        foreach (string number in request.ChannelNumbers)
        {
            if (segmenterService.IsActive(number))
            {
                active.Add(number);
            }
        }

        return Task.FromResult(active);
    }
}
