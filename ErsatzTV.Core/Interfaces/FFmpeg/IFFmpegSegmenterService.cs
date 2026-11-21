using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Errors;
using ErsatzTV.Core.Interfaces.Streaming;
using LanguageExt;

namespace ErsatzTV.Core.Interfaces.FFmpeg;

public interface IFFmpegSegmenterService
{
    ICollection<INextSessionWorker> Workers { get; }
    event EventHandler OnWorkersChanged;
    Task<IDisposable> LockForStart(string channelNumber, CancellationToken cancellationToken);
    bool TryGetWorker(string channelNumber, out INextSessionWorker worker);
    Task<Either<BaseError, Unit>> WaitForReady(
        string channelNumber,
        INextSessionWorker worker,
        int initialSegmentCount,
        TimeSpan startDeadline,
        CancellationToken cancellationToken);
    bool TryAddWorker(string channelNumber, INextSessionWorker worker);
    void RemoveWorker(string channelNumber, INextSessionWorker worker);
    bool IsActive(string channelNumber);
    Task<bool> StopChannel(string channelNumber, CancellationToken cancellationToken);
    Task ReevaluateChannel(string channelNumber, CancellationToken cancellationToken);
    void TouchChannel(string channelNumber, string fileName);
    void PlayoutUpdated(string channelNumber);
}
