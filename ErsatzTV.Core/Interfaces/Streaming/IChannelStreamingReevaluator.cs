namespace ErsatzTV.Core.Interfaces.Streaming;

public interface IChannelStreamingReevaluator
{
    Task<bool> ReevaluateChannelIfNeeded(string channelNumber, CancellationToken cancellationToken);
}
