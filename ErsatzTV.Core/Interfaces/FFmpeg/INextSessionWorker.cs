using ErsatzTV.Core.FFmpeg;
using ErsatzTV.Core.FFmpeg.Engine;

namespace ErsatzTV.Core.Interfaces.FFmpeg;

public interface INextSessionWorker : IDisposable
{
    Task Cancel(CancellationToken cancellationToken);
    void Touch(Option<string> fileName);
    void PlayoutUpdated();
    HlsSessionModel GetModel();
    Task Run(string channelNumber, Option<TimeSpan> idleTimeout, CancellationToken incomingCancellationToken);
    Task WaitForPlaylistSegments(int initialSegmentCount, CancellationToken cancellationToken);
}
