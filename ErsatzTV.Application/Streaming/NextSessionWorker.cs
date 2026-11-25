using System.IO.Abstractions;
using CliWrap;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.FFmpeg;
using ErsatzTV.Core.FFmpeg.Engine;
using ErsatzTV.Core.Interfaces.FFmpeg;
using ErsatzTV.Core.Interfaces.Metadata;
using ErsatzTV.Core.Next.Config;
using ErsatzTV.Core.Streaming;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ErsatzTV.Application.Streaming;

public class NextSessionWorker(
    string channelBinary,
    ChannelConfig channelConfig,
    IFileSystem fileSystem,
    ILocalFileSystem localFileSystem,
    IServiceScopeFactory serviceScopeFactory,
    ILogger<NextSessionWorker> logger)
    : INextSessionWorker
{
    private readonly object _sync = new();
    private readonly TimeSpan _checkpointThreshold = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim _slim = new(1, 1);
    private CancellationTokenSource _cancellationTokenSource;
    private IServiceScope _serviceScope = serviceScopeFactory.CreateScope();
    private bool _disposedValue;
    private string _channelNumber;
    private string _workingDirectory;
    private string _heartbeatFileName;
    private DateTimeOffset _lastTouch;
    private DateTimeOffset _sessionStart;
    private DateTimeOffset _lastCheckpoint;
    private ChannelPlayoutMode _channelPlayoutMode = ChannelPlayoutMode.Continuous;
    private int? _processId;

    public int? ProcessId => _processId;
    public ChannelAirState CurrentAirState { get; set; }
    public bool IsCancellationRequested => _cancellationTokenSource?.IsCancellationRequested ?? false;

    private IMediator Mediator => _serviceScope.ServiceProvider.GetRequiredService<IMediator>();

    void IDisposable.Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (!_disposedValue)
        {
            if (disposing)
            {
                _serviceScope.Dispose();
                _serviceScope = null;
            }

            _disposedValue = true;
        }
    }

    public async Task Cancel(CancellationToken cancellationToken)
    {
        logger.LogInformation("API termination request for HLS session for channel {Channel}", _channelNumber);

        await _slim.WaitAsync(cancellationToken);
        try
        {
            if (_cancellationTokenSource != null)
            {
                await _cancellationTokenSource.CancelAsync();
            }
        }
        finally
        {
            _slim.Release();
        }
    }

    public void Touch(Option<string> fileName)
    {
        lock (_sync)
        {
            _lastTouch = DateTimeOffset.Now;
        }

        if (!string.IsNullOrEmpty(_heartbeatFileName))
        {
            if (!fileSystem.File.Exists(_heartbeatFileName))
            {
                fileSystem.File.WriteAllBytes(_heartbeatFileName, []);
            }
            else
            {
                fileSystem.File.SetLastWriteTimeUtc(_heartbeatFileName, DateTime.UtcNow);
            }
        }
    }

    public void PlayoutUpdated()
    {
        // nothing to do here; channel binary should detect that by itself
    }

    public HlsSessionModel GetModel()
    {
        DateTimeOffset lastTouch;
        lock (_sync)
        {
            lastTouch = _lastTouch;
        }

        return new(_channelNumber, "next", null, lastTouch, _sessionStart, _processId);
    }

    public async Task Run(
        string channelNumber,
        Option<TimeSpan> idleTimeout,
        CancellationToken incomingCancellationToken)
    {
        _channelNumber = channelNumber;
        _cancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(incomingCancellationToken);
        using var checkpointCts = CancellationTokenSource.CreateLinkedTokenSource(_cancellationTokenSource.Token);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(_cancellationTokenSource.Token);
        Task checkpointLoop = Task.CompletedTask;
        Task timeoutLoop = Task.CompletedTask;

        _sessionStart = DateTimeOffset.Now;
        lock (_sync)
        {
            _lastTouch = _sessionStart;
        }
        _lastCheckpoint = _sessionStart;

        foreach (TimeSpan timeout in idleTimeout)
        {
            timeoutLoop = TimeoutLoop(timeout, timeoutCts.Token);
        }

        try
        {
            _workingDirectory = fileSystem.Path.Combine(FileSystemLayout.TranscodeFolder, _channelNumber);
            _heartbeatFileName = fileSystem.Path.Combine(_workingDirectory, ".heartbeat");

            Option<PlayoutModeViewModel> maybePlayout = await Mediator.Send(
                new GetPlayoutModeByChannelNumber(_channelNumber),
                _cancellationTokenSource.Token);

            foreach (PlayoutModeViewModel playout in maybePlayout)
            {
                _channelPlayoutMode = playout.PlayoutMode;

                if (_channelPlayoutMode is ChannelPlayoutMode.OnDemand)
                {
                    checkpointLoop = CheckpointLoop(checkpointCts.Token);

                    await Mediator.Send(
                        new TimeShiftOnDemandPlayout(playout.PlayoutId, _sessionStart, true),
                        _cancellationTokenSource.Token);

                    // next reads serialized playout files rather than the database, so ensure it
                    // sees the time-shifted items before starting the channel process
                    await Mediator.Send(
                        new SyncNextPlayout(_channelNumber),
                        _cancellationTokenSource.Token);
                }
            }

            List<string> arguments = ["run", "--output-folder", _workingDirectory, "--number", channelNumber, "-"];

            string defaultOverlayFile = fileSystem.Path.Combine(
                FileSystemLayout.NextChannelConfigOverlaysFolder,
                "default.json");
            if (fileSystem.File.Exists(defaultOverlayFile))
            {
                arguments.Add(defaultOverlayFile);
            }

            string channelOverlayFile = fileSystem.Path.Combine(
                FileSystemLayout.NextChannelConfigOverlaysFolder,
                $"{channelNumber}.json");
            if (fileSystem.File.Exists(channelOverlayFile))
            {
                arguments.Add(channelOverlayFile);
            }

            CommandTask<CommandResult> commandTask = Cli.Wrap(channelBinary)
                .WithArguments(arguments)
                .WithJsonLogs()
                .WithStandardInputPipe(PipeSource.FromString(channelConfig.ToJson()))
                .WithStandardOutputPipe(PipeTarget.ToDelegate(l => NextLogger.LogNextLine(l, logger)))
                .WithStandardErrorPipe(PipeTarget.ToDelegate(l => NextLogger.LogNextLine(l, logger)))
                //.WithStandardOutputPipe(PipeTarget.ToDelegate(progressParser.ParseLine))
                .WithValidation(CommandResultValidation.None)
                .ExecuteAsync(_cancellationTokenSource.Token);

            _processId = commandTask.ProcessId;

            CommandResult commandResult = await commandTask;

            if (commandResult.ExitCode != 0)
            {
                await _cancellationTokenSource.CancelAsync();

                logger.LogError(
                    "ErsatzTV Next session for channel {Channel} has terminated unsuccessfully with exit code {ExitCode}",
                    _channelNumber,
                    commandResult.ExitCode);
            }
            else
            {
                logger.LogDebug("ErsatzTV Next session has completed for channel {Channel}", _channelNumber);
            }
        }
        catch (Exception ex) when (ex is TaskCanceledException or OperationCanceledException)
        {
            logger.LogInformation("Terminating ErsatzTV Next session for channel {Channel}", _channelNumber);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Error running ErsatzTV Next session");
        }
        finally
        {
            await timeoutCts.CancelAsync();
            try
            {
                await timeoutLoop;
            }
            catch (OperationCanceledException)
            {
                // do nothing
            }

            await checkpointCts.CancelAsync();
            try
            {
                await checkpointLoop;
            }
            catch (OperationCanceledException)
            {
                // do nothing
            }

            try
            {
                await UpdateOnDemandCheckpoint(CancellationToken.None);
            }
            catch
            {
                // do nothing
            }

            try
            {
                localFileSystem.EmptyFolder(_workingDirectory);
            }
            catch
            {
                // do nothing
            }
        }
    }

    public async Task WaitForPlaylistSegments(int initialSegmentCount, CancellationToken cancellationToken)
    {
        string readyFileName = fileSystem.Path.Combine(_workingDirectory, ".ready");

        logger.LogDebug("Waiting for ErsatzTV Next channel to be ready");
        while (!fileSystem.File.Exists(readyFileName))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken);
        }
    }

    internal async Task TimeoutLoop(TimeSpan timeout, CancellationToken cancellationToken)
    {
        TimeSpan pollInterval = TimeSpan.FromMilliseconds(Math.Clamp(timeout.TotalMilliseconds / 4, 100, 1000));
        using var timer = new PeriodicTimer(pollInterval);
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            try
            {
                DateTimeOffset lastTouch;
                lock (_sync)
                {
                    lastTouch = _lastTouch;
                }

                if (DateTimeOffset.Now - lastTouch > timeout)
                {
                    logger.LogInformation(
                        "Idle timeout reached for channel {ChannelNumber} after {Timeout}",
                        _channelNumber,
                        timeout);

                    if (_cancellationTokenSource != null)
                    {
                        await _cancellationTokenSource.CancelAsync();
                    }

                    break;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Failed in timeout loop for channel {Channel}", _channelNumber);
            }
        }
    }

    internal void InitForTest(string channelNumber, CancellationTokenSource cts = null)
    {
        _channelNumber = channelNumber;
        _cancellationTokenSource = cts ?? new CancellationTokenSource();
        _sessionStart = DateTimeOffset.Now;
        lock (_sync)
        {
            _lastTouch = _sessionStart;
        }
    }

    private async Task CheckpointLoop(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(_checkpointThreshold);
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            try
            {
                DateTimeOffset lastTouch;
                lock (_sync)
                {
                    lastTouch = _lastTouch;
                }

                if (lastTouch > _lastCheckpoint)
                {
                    await UpdateOnDemandCheckpoint(cancellationToken);
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to update on demand checkpoint for channel {Channel}", _channelNumber);
            }
        }
    }

    private async Task UpdateOnDemandCheckpoint(CancellationToken cancellationToken)
    {
        DateTimeOffset lastTouch;
        lock (_sync)
        {
            lastTouch = _lastTouch;
        }

        if (_channelPlayoutMode is ChannelPlayoutMode.OnDemand)
        {
            await Mediator.Send(
                new UpdateOnDemandCheckpoint(_channelNumber, lastTouch),
                cancellationToken);
        }

        _lastCheckpoint = lastTouch;
    }
}
