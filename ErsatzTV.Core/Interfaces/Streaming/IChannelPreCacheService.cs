using System;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core.Streaming;
using LanguageExt;

namespace ErsatzTV.Core.Interfaces.Streaming;

public interface IChannelPreCacheService
{
    Option<PreCachedChannelSession> GetPreCachedSession(string channelNumber);
    Option<PreCachedChannelSession> GetPreCachedSession(string channelNumber, DateTimeOffset now);
    Task WarmupChannel(string channelNumber, CancellationToken cancellationToken);
    Task WarmupChannel(string channelNumber, DateTimeOffset now, CancellationToken cancellationToken);
    Task WarmupAllPreCacheChannels(CancellationToken cancellationToken);
    void UpdateSeek(string channelNumber, TimeSpan newSeek);
    void UpdateAllSeeks();
    void Invalidate(string channelNumber);
    void CacheSession(PreCachedChannelSession session);
}
