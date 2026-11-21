using ErsatzTV.Application.Streaming;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.FFmpeg;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Services;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NUnit.Framework;

namespace ErsatzTV.Tests.Services;

[TestFixture]
public class PredictiveWarmupServiceTests
{
    private IServiceScopeFactory _scopeFactory;
    private IServiceScope _scope;
    private IServiceProvider _serviceProvider;
    private IChannelRepository _channelRepository;
    private IFFmpegSegmenterService _segmenterService;
    private IMediator _mediator;
    private PredictiveWarmupService _service;

    [SetUp]
    public void SetUp()
    {
        _scopeFactory = Substitute.For<IServiceScopeFactory>();
        _scope = Substitute.For<IServiceScope>();
        _serviceProvider = Substitute.For<IServiceProvider>();
        _channelRepository = Substitute.For<IChannelRepository>();
        _segmenterService = Substitute.For<IFFmpegSegmenterService>();
        _mediator = Substitute.For<IMediator>();

        _scopeFactory.CreateScope().Returns(_scope);
        _scope.ServiceProvider.Returns(_serviceProvider);
        _serviceProvider.GetService(typeof(IChannelRepository)).Returns(_channelRepository);
        _serviceProvider.GetService(typeof(IMediator)).Returns(_mediator);

        _service = new PredictiveWarmupService(
            _scopeFactory,
            _segmenterService,
            NullLogger<PredictiveWarmupService>.Instance);
    }

    [TearDown]
    public void TearDown()
    {
        _scope?.Dispose();
        _service?.Dispose();
    }

    [Test]
    public async Task WarmUpPreCacheChannels_Should_Dispatch_StartFFmpegNextSession_When_Channel_Is_PreCache_And_Enabled()
    {
        var channel = new Channel(Guid.NewGuid())
        {
            Id = 1,
            Number = "1.1",
            Name = "Canal PreCache",
            IdleBehavior = ChannelIdleBehavior.PreCache,
            IsEnabled = true
        };

        _channelRepository.GetAll(Arg.Any<CancellationToken>())
            .Returns(new List<Channel> { channel });

        _segmenterService.TryGetWorker("1.1", out Arg.Any<INextSessionWorker>())
            .Returns(false);
        _segmenterService.IsActive("1.1")
            .Returns(false);

        await _service.WarmUpPreCacheChannels(CancellationToken.None);

        await _mediator.Received(1).Send(
            Arg.Is<StartFFmpegNextSession>(req =>
                req.ChannelNumber == "1.1" &&
                req.Mode == "segmenter" &&
                req.Scheme == "http" &&
                req.Host == "localhost:8409" &&
                !req.Subtitles),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task WarmUpPreCacheChannels_Should_Not_Dispatch_When_Channel_Has_Active_Worker()
    {
        var channel = new Channel(Guid.NewGuid())
        {
            Id = 1,
            Number = "1.1",
            Name = "Canal PreCache",
            IdleBehavior = ChannelIdleBehavior.PreCache,
            IsEnabled = true
        };

        _channelRepository.GetAll(Arg.Any<CancellationToken>())
            .Returns(new List<Channel> { channel });

        INextSessionWorker worker = Substitute.For<INextSessionWorker>();
        _segmenterService.TryGetWorker("1.1", out Arg.Any<INextSessionWorker>())
            .Returns(x =>
            {
                x[1] = worker;
                return true;
            });

        await _service.WarmUpPreCacheChannels(CancellationToken.None);

        await _mediator.DidNotReceive().Send(
            Arg.Any<StartFFmpegNextSession>(),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task WarmUpPreCacheChannels_Should_Not_Dispatch_When_Channel_Is_Disabled()
    {
        var channel = new Channel(Guid.NewGuid())
        {
            Id = 1,
            Number = "1.1",
            Name = "Canal PreCache",
            IdleBehavior = ChannelIdleBehavior.PreCache,
            IsEnabled = false
        };

        _channelRepository.GetAll(Arg.Any<CancellationToken>())
            .Returns(new List<Channel> { channel });

        await _service.WarmUpPreCacheChannels(CancellationToken.None);

        await _mediator.DidNotReceive().Send(
            Arg.Any<StartFFmpegNextSession>(),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task WarmUpPreCacheChannels_Should_Ignore_Non_PreCache_Channels()
    {
        var channel = new Channel(Guid.NewGuid())
        {
            Id = 2,
            Number = "2.1",
            Name = "Canal Normal",
            IdleBehavior = ChannelIdleBehavior.StopOnDisconnect,
            PlayoutMode = ChannelPlayoutMode.Continuous,
            IsEnabled = true
        };

        _channelRepository.GetAll(Arg.Any<CancellationToken>())
            .Returns(new List<Channel> { channel });

        await _service.WarmUpPreCacheChannels(CancellationToken.None);

        await _mediator.DidNotReceive().Send(
            Arg.Any<StartFFmpegNextSession>(),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task WarmUpAllEligibleChannels_Should_Dispatch_For_PreCache_Predictive_And_Radio()
    {
        var preCacheChannel = new Channel(Guid.NewGuid())
        {
            Id = 1,
            Number = "1.1",
            IdleBehavior = ChannelIdleBehavior.PreCache,
            IsEnabled = true
        };

        var predictiveChannel = new Channel(Guid.NewGuid())
        {
            Id = 2,
            Number = "2.1",
            PlayoutMode = ChannelPlayoutMode.Predictive,
            IsEnabled = true
        };

        var radioChannel = new Channel(Guid.NewGuid())
        {
            Id = 3,
            Number = "3.1",
            Mode = ChannelMode.Radio,
            IsEnabled = true
        };

        var standardChannel = new Channel(Guid.NewGuid())
        {
            Id = 4,
            Number = "4.1",
            IdleBehavior = ChannelIdleBehavior.StopOnDisconnect,
            PlayoutMode = ChannelPlayoutMode.Continuous,
            Mode = ChannelMode.Television,
            IsEnabled = true
        };

        _channelRepository.GetAll(Arg.Any<CancellationToken>())
            .Returns(new List<Channel> { preCacheChannel, predictiveChannel, radioChannel, standardChannel });

        _segmenterService.TryGetWorker(Arg.Any<string>(), out Arg.Any<INextSessionWorker>())
            .Returns(false);
        _segmenterService.IsActive(Arg.Any<string>())
            .Returns(false);

        await _service.WarmUpAllEligibleChannels(CancellationToken.None);

        await _mediator.Received(1).Send(
            Arg.Is<StartFFmpegNextSession>(req => req.ChannelNumber == "1.1"),
            Arg.Any<CancellationToken>());

        await _mediator.Received(1).Send(
            Arg.Is<StartFFmpegNextSession>(req => req.ChannelNumber == "2.1"),
            Arg.Any<CancellationToken>());

        await _mediator.Received(1).Send(
            Arg.Is<StartFFmpegNextSession>(req => req.ChannelNumber == "3.1"),
            Arg.Any<CancellationToken>());

        await _mediator.DidNotReceive().Send(
            Arg.Is<StartFFmpegNextSession>(req => req.ChannelNumber == "4.1"),
            Arg.Any<CancellationToken>());
    }
}
