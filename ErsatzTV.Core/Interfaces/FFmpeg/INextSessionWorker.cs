using ErsatzTV.Core.FFmpeg;
using ErsatzTV.Core.FFmpeg.Engine;
using ErsatzTV.Core.Streaming;

namespace ErsatzTV.Core.Interfaces.FFmpeg;

public interface INextSessionWorker : IDisposable
{
    int? ProcessId { get; }
    ChannelAirState CurrentAirState { get; set; }
    Task Cancel(CancellationToken cancellationToken);
    void Touch(Option<string> fileName);
    void PlayoutUpdated();
    HlsSessionModel GetModel();
    Task Run(string channelNumber, Option<TimeSpan> idleTimeout, CancellationToken incomingCancellationToken);
    Task WaitForPlaylistSegments(int initialSegmentCount, CancellationToken cancellationToken);
}
