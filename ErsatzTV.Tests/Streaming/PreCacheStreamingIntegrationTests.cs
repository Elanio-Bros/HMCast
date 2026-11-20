using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Threading;
using System.Threading.Tasks;
using CliWrap;
using ErsatzTV.Application.Artworks;
using ErsatzTV.Application.Channels;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Application.Streaming;
using ErsatzTV.Controllers;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.FFmpeg;
using ErsatzTV.Core.FFmpeg.Engine;
using ErsatzTV.Core.Interfaces.FFmpeg;
using ErsatzTV.Core.Interfaces.Metadata;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Streaming;
using ErsatzTV.Core.Streaming;
using ErsatzTV.Core.FFmpeg.Engine.OutputFormat;
using LanguageExt;
using static LanguageExt.Prelude;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Tests.Streaming;

[TestFixture]
public class PreCacheStreamingTeste
{
    private CancellationTokenSource? _cts;
    private HlsSessionWorker? _activeWorker;

    [SetUp]
    public void SetUp()
    {
        _cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
    }

    [TearDown]
    public void TearDown()
    {
        try
        {
            _cts?.Cancel();
            _cts?.Dispose();
        }
        catch
        {
            // ignore
        }
        finally
        {
            _cts = null;
        }

        try
        {
            ((IDisposable?)_activeWorker)?.Dispose();
        }
        catch
        {
            // ignore
        }
        finally
        {
            _activeWorker = null;
        }
    }

    private static PreCachedChannelSession CreatePreCachedSession(string channelNumber)
    {
        var playoutItem = new PlayoutItem
        {
            Start = DateTime.UtcNow,
            Finish = DateTime.UtcNow.AddMinutes(30)
        };

        return new PreCachedChannelSession(
            channelNumber,
            1,
            playoutItem,
            playoutItem,
            "/media/test.mp4",
            TimeSpan.FromSeconds(5),
            DateTimeOffset.UtcNow.AddSeconds(-2),
            DateTimeOffset.UtcNow.AddMinutes(30));
    }

    private static ChannelViewModel CreateChannelViewModel(
        int id,
        string number,
        ChannelIdleBehavior idleBehavior,
        StreamingMode streamingMode)
    {
        return new ChannelViewModel(
            id,
            number,
            $"Channel {number}",
            "Group",
            string.Empty,
            1,
            null,
            ArtworkContentTypeModel.None,
            default,
            string.Empty,
            string.Empty,
            string.Empty,
            default,
            default,
            null,
            null,
            StreamingEngine.Next,
            default,
            streamingMode,
            1,
            string.Empty,
            default,
            default,
            string.Empty,
            default,
            default,
            idleBehavior,
            true,
            true,
            default);
    }

    private static PlayoutItemProcessModel CreateDummyProcessModel()
    {
        Command processCommand = Cli.Wrap("cmd.exe").WithArguments("/c exit 0");
        return new PlayoutItemProcessModel(
            processCommand,
            Option<GraphicsEngineContext>.None,
            Option<TimeSpan>.None,
            DateTimeOffset.Now.AddSeconds(10),
            isComplete: true,
            Option<long>.None,
            Option<int>.None,
            Option<TimeSpan>.None,
            isWorkingAhead: true);
    }

    [Test]
    [CancelAfter(30000)]
    public async Task IptvController_PreCache_Hit_Should_Log_PreCacheHit_And_Ram_Tuning()
    {
        const string channelNumber = "10.1";
        var mediator = Substitute.For<IMediator>();
        var preCacheService = Substitute.For<IChannelPreCacheService>();
        var logger = new TestLogger<IptvController>();

        ChannelViewModel channel = CreateChannelViewModel(
            1,
            channelNumber,
            ChannelIdleBehavior.PreCache,
            StreamingMode.TransportStreamHybrid);

        mediator.Send(Arg.Any<GetChannelByNumber>(), Arg.Any<CancellationToken>())
            .Returns(Option<ChannelViewModel>.Some(channel));

        PlayoutItemProcessModel processModel = CreateDummyProcessModel();
        mediator.Send(Arg.Any<GetWrappedProcessByChannelNumber>(), Arg.Any<CancellationToken>())
            .Returns(Right<BaseError, PlayoutItemProcessModel>(processModel));

        PreCachedChannelSession preCachedSession = CreatePreCachedSession(channelNumber);
        preCacheService.GetPreCachedSession(channelNumber, Arg.Any<DateTimeOffset>())
            .Returns(Option<PreCachedChannelSession>.Some(preCachedSession));
        preCacheService.GetPreCachedSession(channelNumber)
            .Returns(Option<PreCachedChannelSession>.Some(preCachedSession));

        var graphicsEngine = Substitute.For<IGraphicsEngine>();
        var segmenterService = Substitute.For<IFFmpegSegmenterService>();

        var controller = new IptvController(
            mediator,
            graphicsEngine,
            logger,
            segmenterService,
            preCacheService)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext()
            }
        };
        controller.Request.Scheme = "http";
        controller.Request.Host = new HostString("localhost", 8409);

        IActionResult result = await controller.GetTransportStreamVideo(channelNumber, "ts");

        result.ShouldBeOfType<FileStreamResult>();
        preCacheService.Received(1).GetPreCachedSession(channelNumber);

        logger.Entries.ShouldContain(e => e.Contains("tuned using PreCache RAM zero-delay session") && e.Contains(channelNumber));
        logger.Entries.ShouldContain(e => e.Contains("precache_hit:") && e.Contains(channelNumber));
        logger.Entries.ShouldNotContain(e => e.Contains("precache_miss:"));
    }

    [Test]
    [CancelAfter(30000)]
    public async Task IptvController_PreCache_Miss_Should_Log_PreCacheMiss()
    {
        const string channelNumber = "10.2";
        var mediator = Substitute.For<IMediator>();
        var preCacheService = Substitute.For<IChannelPreCacheService>();
        var logger = new TestLogger<IptvController>();

        ChannelViewModel channel = CreateChannelViewModel(
            2,
            channelNumber,
            ChannelIdleBehavior.PreCache,
            StreamingMode.TransportStreamHybrid);

        mediator.Send(Arg.Any<GetChannelByNumber>(), Arg.Any<CancellationToken>())
            .Returns(Option<ChannelViewModel>.Some(channel));

        PlayoutItemProcessModel processModel = CreateDummyProcessModel();
        mediator.Send(Arg.Any<GetWrappedProcessByChannelNumber>(), Arg.Any<CancellationToken>())
            .Returns(Right<BaseError, PlayoutItemProcessModel>(processModel));

        preCacheService.GetPreCachedSession(channelNumber, Arg.Any<DateTimeOffset>())
            .Returns(Option<PreCachedChannelSession>.None);
        preCacheService.GetPreCachedSession(channelNumber)
            .Returns(Option<PreCachedChannelSession>.None);

        var graphicsEngine = Substitute.For<IGraphicsEngine>();
        var segmenterService = Substitute.For<IFFmpegSegmenterService>();

        var controller = new IptvController(
            mediator,
            graphicsEngine,
            logger,
            segmenterService,
            preCacheService)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext()
            }
        };
        controller.Request.Scheme = "http";
        controller.Request.Host = new HostString("localhost", 8409);

        IActionResult result = await controller.GetTransportStreamVideo(channelNumber, "ts");

        result.ShouldBeOfType<FileStreamResult>();
        preCacheService.Received(1).GetPreCachedSession(channelNumber);

        logger.Entries.ShouldContain(e => e.Contains("precache_miss:") && e.Contains(channelNumber));
        logger.Entries.ShouldNotContain(e => e.Contains("precache_hit:"));
        logger.Entries.ShouldNotContain(e => e.Contains("tuned using PreCache RAM zero-delay session"));
    }

    [Test]
    [CancelAfter(30000)]
    public async Task IptvController_NonPreCache_Should_Never_Consult_PreCacheService()
    {
        const string channelNumber = "10.3";
        var mediator = Substitute.For<IMediator>();
        var preCacheService = Substitute.For<IChannelPreCacheService>();
        var logger = new TestLogger<IptvController>();

        ChannelViewModel channel = CreateChannelViewModel(
            3,
            channelNumber,
            ChannelIdleBehavior.StopOnDisconnect,
            StreamingMode.TransportStreamHybrid);

        mediator.Send(Arg.Any<GetChannelByNumber>(), Arg.Any<CancellationToken>())
            .Returns(Option<ChannelViewModel>.Some(channel));

        PlayoutItemProcessModel processModel = CreateDummyProcessModel();
        mediator.Send(Arg.Any<GetWrappedProcessByChannelNumber>(), Arg.Any<CancellationToken>())
            .Returns(Right<BaseError, PlayoutItemProcessModel>(processModel));

        var graphicsEngine = Substitute.For<IGraphicsEngine>();
        var segmenterService = Substitute.For<IFFmpegSegmenterService>();

        var controller = new IptvController(
            mediator,
            graphicsEngine,
            logger,
            segmenterService,
            preCacheService)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext()
            }
        };
        controller.Request.Scheme = "http";
        controller.Request.Host = new HostString("localhost", 8409);

        IActionResult result = await controller.GetTransportStreamVideo(channelNumber, "ts");

        result.ShouldBeOfType<FileStreamResult>();
        preCacheService.DidNotReceiveWithAnyArgs().GetPreCachedSession(default!);

        logger.Entries.ShouldNotContain(e => e.Contains("precache_hit:"));
        logger.Entries.ShouldNotContain(e => e.Contains("precache_miss:"));
        logger.Entries.ShouldNotContain(e => e.Contains("tuned using PreCache RAM zero-delay session"));
    }

    [Test]
    [CancelAfter(30000)]
    public async Task HlsSessionWorker_PreCache_Hit_Should_Log_PreCacheHit()
    {
        const string channelNumber = "20.1";
        string transcodeFolder = Path.Combine(FileSystemLayout.TranscodeFolder, channelNumber);
        Directory.CreateDirectory(transcodeFolder);

        var mediator = Substitute.For<IMediator>();
        var preCacheService = Substitute.For<IChannelPreCacheService>();
        var logger = new TestLogger<HlsSessionWorker>();

        ChannelViewModel channel = CreateChannelViewModel(
            201,
            channelNumber,
            ChannelIdleBehavior.PreCache,
            StreamingMode.HttpLiveStreamingSegmenter);

        mediator.Send(Arg.Any<GetChannelByNumber>(), Arg.Any<CancellationToken>())
            .Returns(Option<ChannelViewModel>.Some(channel));

        mediator.Send(Arg.Any<GetPlayoutIdByChannelNumber>(), Arg.Any<CancellationToken>())
            .Returns(Option<int>.None);

        mediator.Send(Arg.Any<GetSlugSecondsByChannelNumber>(), Arg.Any<CancellationToken>())
            .Returns(Option<double>.None);

        logger.OnLog = msg =>
        {
            if (msg.Contains("precache_hit:") || msg.Contains("precache_miss:"))
            {
                _cts.Cancel();
            }
        };

        PlayoutItemProcessModel processModel = CreateDummyProcessModel();
        mediator.Send(Arg.Any<FFmpegProcessRequest>(), Arg.Any<CancellationToken>())
            .Returns(Right<BaseError, PlayoutItemProcessModel>(processModel));

        PreCachedChannelSession preCachedSession = CreatePreCachedSession(channelNumber);
        preCacheService.GetPreCachedSession(channelNumber, Arg.Any<DateTimeOffset>())
            .Returns(Option<PreCachedChannelSession>.Some(preCachedSession));
        preCacheService.GetPreCachedSession(channelNumber)
            .Returns(Option<PreCachedChannelSession>.Some(preCachedSession));

        var scopeFactory = Substitute.For<IServiceScopeFactory>();
        var scope = Substitute.For<IServiceScope>();
        var serviceProvider = Substitute.For<IServiceProvider>();

        scopeFactory.CreateScope().Returns(scope);
        scope.ServiceProvider.Returns(serviceProvider);
        serviceProvider.GetService(typeof(IMediator)).Returns(mediator);
        serviceProvider.GetService(typeof(IChannelPreCacheService)).Returns(preCacheService);
        serviceProvider.GetService(typeof(IChannelFallbackSlateService)).Returns(Substitute.For<IChannelFallbackSlateService>());
        serviceProvider.GetService(typeof(IChannelRepository)).Returns(Substitute.For<IChannelRepository>());

        var configElementRepo = Substitute.For<IConfigElementRepository>();
        configElementRepo.GetValue<int>(ConfigElementKey.FFmpegWorkAheadSegmenters, Arg.Any<CancellationToken>())
            .Returns(Option<int>.Some(1));

        var localFileSystem = Substitute.For<ILocalFileSystem>();
        localFileSystem.ListFiles(Arg.Any<string>()).Returns(System.Array.Empty<string>());

        var fileSystem = Substitute.For<IFileSystem>();
        fileSystem.File.Exists(Arg.Any<string>()).Returns(false);
        fileSystem.Directory.GetFiles(Arg.Any<string>(), Arg.Any<string>()).Returns(System.Array.Empty<string>());

        var graphicsEngine = Substitute.For<IGraphicsEngine>();
        var playlistFilter = Substitute.For<IHlsPlaylistFilter>();
        var initSegmentCache = Substitute.For<IHlsInitSegmentCache>();

        var worker = new HlsSessionWorker(
            scopeFactory,
            graphicsEngine,
            OutputFormatKind.Mp4,
            playlistFilter,
            initSegmentCache,
            configElementRepo,
            fileSystem,
            localFileSystem,
            logger,
            Option<ErsatzTV.Core.FFmpeg.Engine.FrameRate>.None);
        _activeWorker = worker;

        await worker.Run(channelNumber, Option<TimeSpan>.None, _cts!.Token);

        foreach (string entry in logger.Entries)
        {
            TestContext.Out.WriteLine($"[LOG] {entry}");
        }

        preCacheService.ReceivedWithAnyArgs(1).GetPreCachedSession(channelNumber, Arg.Any<DateTimeOffset>());
        logger.Entries.ShouldContain(e => e.Contains("precache_hit:") && e.Contains(channelNumber));
        logger.Entries.ShouldNotContain(e => e.Contains("precache_miss:"));
    }

    [Test]
    [CancelAfter(30000)]
    public async Task HlsSessionWorker_PreCache_Miss_Should_Log_PreCacheMiss()
    {
        const string channelNumber = "20.2";
        string transcodeFolder = Path.Combine(FileSystemLayout.TranscodeFolder, channelNumber);
        Directory.CreateDirectory(transcodeFolder);

        var mediator = Substitute.For<IMediator>();
        var preCacheService = Substitute.For<IChannelPreCacheService>();
        var logger = new TestLogger<HlsSessionWorker>();

        ChannelViewModel channel = CreateChannelViewModel(
            202,
            channelNumber,
            ChannelIdleBehavior.PreCache,
            StreamingMode.HttpLiveStreamingSegmenter);

        mediator.Send(Arg.Any<GetChannelByNumber>(), Arg.Any<CancellationToken>())
            .Returns(Option<ChannelViewModel>.Some(channel));

        mediator.Send(Arg.Any<GetPlayoutIdByChannelNumber>(), Arg.Any<CancellationToken>())
            .Returns(Option<int>.None);

        mediator.Send(Arg.Any<GetSlugSecondsByChannelNumber>(), Arg.Any<CancellationToken>())
            .Returns(Option<double>.None);

        logger.OnLog = msg =>
        {
            if (msg.Contains("precache_hit:") || msg.Contains("precache_miss:"))
            {
                _cts.Cancel();
            }
        };

        PlayoutItemProcessModel processModel = CreateDummyProcessModel();
        mediator.Send(Arg.Any<FFmpegProcessRequest>(), Arg.Any<CancellationToken>())
            .Returns(Right<BaseError, PlayoutItemProcessModel>(processModel));

        preCacheService.GetPreCachedSession(channelNumber, Arg.Any<DateTimeOffset>())
            .Returns(Option<PreCachedChannelSession>.None);
        preCacheService.GetPreCachedSession(channelNumber)
            .Returns(Option<PreCachedChannelSession>.None);

        var scopeFactory = Substitute.For<IServiceScopeFactory>();
        var scope = Substitute.For<IServiceScope>();
        var serviceProvider = Substitute.For<IServiceProvider>();

        scopeFactory.CreateScope().Returns(scope);
        scope.ServiceProvider.Returns(serviceProvider);
        serviceProvider.GetService(typeof(IMediator)).Returns(mediator);
        serviceProvider.GetService(typeof(IChannelPreCacheService)).Returns(preCacheService);
        serviceProvider.GetService(typeof(IChannelFallbackSlateService)).Returns(Substitute.For<IChannelFallbackSlateService>());
        serviceProvider.GetService(typeof(IChannelRepository)).Returns(Substitute.For<IChannelRepository>());

        var configElementRepo = Substitute.For<IConfigElementRepository>();
        configElementRepo.GetValue<int>(ConfigElementKey.FFmpegWorkAheadSegmenters, Arg.Any<CancellationToken>())
            .Returns(Option<int>.Some(1));

        var localFileSystem = Substitute.For<ILocalFileSystem>();
        localFileSystem.ListFiles(Arg.Any<string>()).Returns(System.Array.Empty<string>());

        var fileSystem = Substitute.For<IFileSystem>();
        fileSystem.File.Exists(Arg.Any<string>()).Returns(false);
        fileSystem.Directory.GetFiles(Arg.Any<string>(), Arg.Any<string>()).Returns(System.Array.Empty<string>());

        var graphicsEngine = Substitute.For<IGraphicsEngine>();
        var playlistFilter = Substitute.For<IHlsPlaylistFilter>();
        var initSegmentCache = Substitute.For<IHlsInitSegmentCache>();

        var worker = new HlsSessionWorker(
            scopeFactory,
            graphicsEngine,
            OutputFormatKind.Mp4,
            playlistFilter,
            initSegmentCache,
            configElementRepo,
            fileSystem,
            localFileSystem,
            logger,
            Option<ErsatzTV.Core.FFmpeg.Engine.FrameRate>.None);
        _activeWorker = worker;

        await worker.Run(channelNumber, Option<TimeSpan>.None, _cts!.Token);

        foreach (string entry in logger.Entries)
        {
            TestContext.Out.WriteLine($"[LOG] {entry}");
        }

        preCacheService.ReceivedWithAnyArgs(1).GetPreCachedSession(channelNumber, Arg.Any<DateTimeOffset>());
        logger.Entries.ShouldContain(e => e.Contains("precache_miss:") && e.Contains(channelNumber));
        logger.Entries.ShouldNotContain(e => e.Contains("precache_hit:"));
    }

    [Test]
    [CancelAfter(30000)]
    public async Task HlsSessionWorker_NonPreCache_Should_Never_Consult_PreCacheService()
    {
        const string channelNumber = "20.3";
        string transcodeFolder = Path.Combine(FileSystemLayout.TranscodeFolder, channelNumber);
        Directory.CreateDirectory(transcodeFolder);

        var mediator = Substitute.For<IMediator>();
        var preCacheService = Substitute.For<IChannelPreCacheService>();
        var logger = new TestLogger<HlsSessionWorker>();

        ChannelViewModel channel = CreateChannelViewModel(
            203,
            channelNumber,
            ChannelIdleBehavior.StopOnDisconnect,
            StreamingMode.HttpLiveStreamingSegmenter);

        mediator.Send(Arg.Any<GetChannelByNumber>(), Arg.Any<CancellationToken>())
            .Returns(Option<ChannelViewModel>.Some(channel));

        mediator.Send(Arg.Any<GetPlayoutIdByChannelNumber>(), Arg.Any<CancellationToken>())
            .Returns(Option<int>.None);

        mediator.Send(Arg.Any<GetSlugSecondsByChannelNumber>(), Arg.Any<CancellationToken>())
            .Returns(Option<double>.None);

        PlayoutItemProcessModel processModel = CreateDummyProcessModel();
        mediator.Send(Arg.Any<FFmpegProcessRequest>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                _cts.Cancel();
                return Right<BaseError, PlayoutItemProcessModel>(processModel);
            });

        var scopeFactory = Substitute.For<IServiceScopeFactory>();
        var scope = Substitute.For<IServiceScope>();
        var serviceProvider = Substitute.For<IServiceProvider>();

        scopeFactory.CreateScope().Returns(scope);
        scope.ServiceProvider.Returns(serviceProvider);
        serviceProvider.GetService(typeof(IMediator)).Returns(mediator);
        serviceProvider.GetService(typeof(IChannelPreCacheService)).Returns(preCacheService);
        serviceProvider.GetService(typeof(IChannelFallbackSlateService)).Returns(Substitute.For<IChannelFallbackSlateService>());
        serviceProvider.GetService(typeof(IChannelRepository)).Returns(Substitute.For<IChannelRepository>());

        var configElementRepo = Substitute.For<IConfigElementRepository>();
        configElementRepo.GetValue<int>(ConfigElementKey.FFmpegWorkAheadSegmenters, Arg.Any<CancellationToken>())
            .Returns(Option<int>.Some(1));

        var localFileSystem = Substitute.For<ILocalFileSystem>();
        localFileSystem.ListFiles(Arg.Any<string>()).Returns(System.Array.Empty<string>());

        var fileSystem = Substitute.For<IFileSystem>();
        fileSystem.File.Exists(Arg.Any<string>()).Returns(false);
        fileSystem.Directory.GetFiles(Arg.Any<string>(), Arg.Any<string>()).Returns(System.Array.Empty<string>());

        var graphicsEngine = Substitute.For<IGraphicsEngine>();
        var playlistFilter = Substitute.For<IHlsPlaylistFilter>();
        var initSegmentCache = Substitute.For<IHlsInitSegmentCache>();

        var worker = new HlsSessionWorker(
            scopeFactory,
            graphicsEngine,
            OutputFormatKind.Mp4,
            playlistFilter,
            initSegmentCache,
            configElementRepo,
            fileSystem,
            localFileSystem,
            logger,
            Option<ErsatzTV.Core.FFmpeg.Engine.FrameRate>.None);
        _activeWorker = worker;

        await worker.Run(channelNumber, Option<TimeSpan>.None, _cts!.Token);

        preCacheService.DidNotReceiveWithAnyArgs().GetPreCachedSession(default!);
        logger.Entries.ShouldNotContain(e => e.Contains("precache_hit:"));
        logger.Entries.ShouldNotContain(e => e.Contains("precache_miss:"));
    }

    private sealed class TestLogger<T> : ILogger<T>
    {
        public List<string> Entries { get; } = [];
        public Action<string>? OnLog { get; set; }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            string msg = formatter(state, exception);
            Entries.Add(msg);
            OnLog?.Invoke(msg);
        }
    }
}
