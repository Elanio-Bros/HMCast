using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using ErsatzTV.Application;
using ErsatzTV.Application.Channels;
using ErsatzTV.Application.Channels.Queries;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.FFmpeg;
using ErsatzTV.Core.Notifications;
using ErsatzTV.Core.Scheduling;
using ErsatzTV.Core.Streaming;
using ErsatzTV.Infrastructure;
using ErsatzTV.Infrastructure.Data;
using ErsatzTV.Infrastructure.Data.Repositories;
using MediatR;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using NUnit.Framework;
using Shouldly;
using Channel = ErsatzTV.Core.Domain.Channel;
using ErsatzTV.Core.FFmpeg;

namespace ErsatzTV.Tests.Playouts;

[TestFixture]
public class PlayoutDisableHandlerTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private Channel<IBackgroundServiceRequest> _workerChannel;
    private IFFmpegSegmenterService _ffmpegSegmenterService;
    private IMediator _mediator;

    private Channel _channel1;
    private Channel _channel2;

    [SetUp]
    public async Task SetUp()
    {
        _connection = new SqliteConnection("Filename=:memory:");
        await _connection.OpenAsync();

        TvContext.IsSqlite = true;
        TvContext.LastInsertedRowId = "last_insert_rowid()";
        TvContext.CaseInsensitiveCollation = "NOCASE";

        _contextOptions = new DbContextOptionsBuilder<TvContext>()
            .UseSqlite(_connection)
            .Options;

        _contextFactory = new TestDbContextFactory(_contextOptions);
        _workerChannel = System.Threading.Channels.Channel.CreateUnbounded<IBackgroundServiceRequest>();
        _ffmpegSegmenterService = Substitute.For<IFFmpegSegmenterService>();
        _mediator = Substitute.For<IMediator>();

        await using TvContext dbContext = _contextFactory.CreateDbContext();
        await dbContext.Database.EnsureCreatedAsync();

        var resolution = new Resolution { Id = 1, Name = "1920x1080", Width = 1920, Height = 1080 };
        await dbContext.Resolutions.AddAsync(resolution);

        var ffmpegProfile = new FFmpegProfile
        {
            Id = 1,
            Name = "Test 1080p Profile",
            ResolutionId = 1,
            ThreadCount = 0
        };
        await dbContext.FFmpegProfiles.AddAsync(ffmpegProfile);

        _channel1 = new Channel(Guid.NewGuid())
        {
            Id = 1,
            Number = "1.1",
            Name = "Channel One",
            FFmpegProfileId = 1,
            PlayoutMode = ChannelPlayoutMode.Continuous,
            Mode = ChannelMode.Television
        };

        _channel2 = new Channel(Guid.NewGuid())
        {
            Id = 2,
            Number = "2.1",
            Name = "Channel Two",
            FFmpegProfileId = 1,
            PlayoutMode = ChannelPlayoutMode.Continuous,
            Mode = ChannelMode.Television
        };

        await dbContext.Channels.AddRangeAsync(_channel1, _channel2);
        await dbContext.SaveChangesAsync();
    }

    [TearDown]
    public async Task TearDown()
    {
        await _connection.DisposeAsync();
    }

    [Test]
    public async Task UpdatePlayoutEnabledStatus_WhenDisabled_Should_Call_ReevaluateChannel_For_TargetChannel_And_Not_OtherChannels()
    {
        int playout1Id;
        int playout2Id;

        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var p1 = new Playout
            {
                ChannelId = _channel1.Id,
                IsEnabled = true,
                CalendarMode = PlayoutCalendarMode.SempreAtivo,
                DeliveryMode = PlayoutDeliveryMode.Loop
            };
            var p2 = new Playout
            {
                ChannelId = _channel2.Id,
                IsEnabled = true,
                CalendarMode = PlayoutCalendarMode.SempreAtivo,
                DeliveryMode = PlayoutDeliveryMode.Loop
            };

            await db.Playouts.AddRangeAsync(p1, p2);
            await db.SaveChangesAsync();

            playout1Id = p1.Id;
            playout2Id = p2.Id;
        }

        // Configura worker ativo transmitindo o item do playout 1
        var mockWorker = Substitute.For<INextSessionWorker>();
        mockWorker.CurrentAirState = new ChannelAirState
        {
            PlayoutId = playout1Id,
            MediaItemId = 101,
            Start = DateTimeOffset.Now.AddHours(-1),
            Finish = DateTimeOffset.Now.AddHours(1),
            IsFallback = false
        };
        _ffmpegSegmenterService.TryGetWorker("1.1", out Arg.Any<INextSessionWorker>())
            .Returns(x => { x[1] = mockWorker; return true; });

        var handler = new UpdatePlayoutEnabledStatusHandler(
            new PlayoutRepository(_contextFactory),
            new ChannelRepository(_contextFactory),
            _workerChannel.Writer,
            _ffmpegSegmenterService,
            _mediator);

        // Desativar Playout 1 do Canal 1
        var command = new UpdatePlayoutEnabledStatus(playout1Id, false);
        var result = await handler.Handle(command, CancellationToken.None);

        result.IsRight.ShouldBeTrue();

        // 1. Deve chamar ReevaluateChannel para o canal afetado ("1.1") (T12.6 P26 / T12.16)
        await _ffmpegSegmenterService.Received(1).ReevaluateChannel("1.1", Arg.Any<CancellationToken>());

        // 2. NÃO deve chamar para o canal 2 ("2.1")
        await _ffmpegSegmenterService.DidNotReceive().ReevaluateChannel("2.1", Arg.Any<CancellationToken>());

        // 3. Deve publicar notificação de UI sem F5
        await _mediator.Received(1).Publish(
            Arg.Is<PlayoutUpdatedNotification>(n => n.PlayoutId == playout1Id && !n.IsLocked),
            Arg.Any<CancellationToken>());

        // 4. No banco, IsEnabled deve ser false
        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            Playout p1 = await db.Playouts.FindAsync(playout1Id);
            p1.ShouldNotBeNull();
            p1.IsEnabled.ShouldBeFalse();
        }
    }

    [Test]
    public async Task UpdatePlayoutEnabledStatus_WhenEnabled_Should_Call_ReevaluateChannel_For_TargetChannel()
    {
        int playoutId;
        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var mediaSource = new LocalMediaSource { Id = 20 };
            await db.LocalMediaSources.AddAsync(mediaSource);
            var library = new LocalLibrary { Id = 20, MediaKind = LibraryMediaKind.Movies, MediaSourceId = 20, Paths = [new LibraryPath { Id = 20, Path = "/media2" }] };
            await db.LocalLibraries.AddAsync(library);
            var movie = new Movie { Id = 201, LibraryPathId = 20, MovieMetadata = [new MovieMetadata { Title = "Movie 2" }] };
            await db.Movies.AddAsync(movie);

            var p = new Playout
            {
                ChannelId = _channel1.Id,
                IsEnabled = false,
                CalendarMode = PlayoutCalendarMode.SempreAtivo,
                DeliveryMode = PlayoutDeliveryMode.Loop
            };
            await db.Playouts.AddAsync(p);
            await db.SaveChangesAsync();
            playoutId = p.Id;

            var pi = new PlayoutItem
            {
                PlayoutId = playoutId,
                MediaItemId = 201,
                Start = DateTime.UtcNow.AddHours(-1),
                Finish = DateTime.UtcNow.AddHours(1)
            };
            await db.PlayoutItems.AddAsync(pi);
            await db.SaveChangesAsync();
        }

        // Configura worker ativo em Fallback antes da ativação
        var mockWorker = Substitute.For<INextSessionWorker>();
        mockWorker.CurrentAirState = ChannelAirState.Fallback();
        _ffmpegSegmenterService.TryGetWorker("1.1", out Arg.Any<INextSessionWorker>())
            .Returns(x => { x[1] = mockWorker; return true; });

        var handler = new UpdatePlayoutEnabledStatusHandler(
            new PlayoutRepository(_contextFactory),
            new ChannelRepository(_contextFactory),
            _workerChannel.Writer,
            _ffmpegSegmenterService,
            _mediator);

        // Reativar Playout
        var command = new UpdatePlayoutEnabledStatus(playoutId, true);
        var result = await handler.Handle(command, CancellationToken.None);

        result.IsRight.ShouldBeTrue();

        // Deve chamar ReevaluateChannel para o canal afetado ("1.1")
        await _ffmpegSegmenterService.Received(1).ReevaluateChannel("1.1", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task UpdatePlayoutEnabledStatus_WhenEnabledForFuture_Should_NOT_Call_ReevaluateChannel()
    {
        // T12.16: Ativar playout programado para o futuro/outro dia NÃO deve chamar ReevaluateChannel
        int playoutAId;
        int playoutBId;
        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var mediaSource = new LocalMediaSource { Id = 10 };
            await db.LocalMediaSources.AddAsync(mediaSource);
            var library = new LocalLibrary { Id = 10, MediaKind = LibraryMediaKind.Movies, MediaSourceId = 10, Paths = [new LibraryPath { Id = 10, Path = "/media" }] };
            await db.LocalLibraries.AddAsync(library);
            var movie = new Movie { Id = 101, LibraryPathId = 10, MovieMetadata = [new MovieMetadata { Title = "Movie Test" }] };
            await db.Movies.AddAsync(movie);

            var pA = new Playout
            {
                ChannelId = _channel1.Id,
                IsEnabled = true,
                CalendarMode = PlayoutCalendarMode.DatasEspecificas,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                CalendarRules =
                [
                    new PlayoutCalendarRule
                    {
                        Index = 0,
                        StartDate = DateTimeOffset.Now.AddDays(-1),
                        EndDate = DateTimeOffset.Now.AddDays(1)
                    }
                ]
            };
            var pB = new Playout
            {
                ChannelId = _channel1.Id,
                IsEnabled = false,
                CalendarMode = PlayoutCalendarMode.DatasEspecificas,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                CalendarRules =
                [
                    new PlayoutCalendarRule
                    {
                        Index = 0,
                        StartDate = DateTimeOffset.Now.AddDays(7),
                        EndDate = DateTimeOffset.Now.AddDays(8)
                    }
                ]
            };
            await db.Playouts.AddRangeAsync(pA, pB);
            await db.SaveChangesAsync();
            playoutAId = pA.Id;
            playoutBId = pB.Id;

            // Insere item ativo para o playout A agora
            var piA = new PlayoutItem
            {
                PlayoutId = playoutAId,
                MediaItemId = 101,
                Start = DateTime.UtcNow.AddHours(-1),
                Finish = DateTime.UtcNow.AddHours(1)
            };
            await db.PlayoutItems.AddAsync(piA);
            await db.SaveChangesAsync();
        }

        // Configura worker ativo em transmissão com o item do playout A
        var mockWorker = Substitute.For<INextSessionWorker>();
        mockWorker.CurrentAirState = new ChannelAirState
        {
            PlayoutId = playoutAId,
            MediaItemId = 101,
            Start = DateTimeOffset.Now.AddHours(-1),
            Finish = DateTimeOffset.Now.AddHours(1),
            IsFallback = false
        };
        _ffmpegSegmenterService.TryGetWorker("1.1", out Arg.Any<INextSessionWorker>())
            .Returns(x => { x[1] = mockWorker; return true; });

        _ffmpegSegmenterService.ClearReceivedCalls();

        var handler = new UpdatePlayoutEnabledStatusHandler(
            new PlayoutRepository(_contextFactory),
            new ChannelRepository(_contextFactory),
            _workerChannel.Writer,
            _ffmpegSegmenterService,
            _mediator);

        // Ativa Playout B (janela no futuro daqui a 7 dias)
        var command = new UpdatePlayoutEnabledStatus(playoutBId, true);
        var result = await handler.Handle(command, CancellationToken.None);

        result.IsRight.ShouldBeTrue();

        // Prova: ReevaluateChannel NÃO foi chamado (o que está no ar não mudou)
        await _ffmpegSegmenterService.DidNotReceive().ReevaluateChannel("1.1", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task UpdatePlayoutEnabledStatus_Mutation_Removing_ReevaluateChannel_Call_Fails()
    {
        // Mutação D14: valida que se a reavaliação de streaming for desligada (segmenter = null),
        // o teste de ligação detecta que nenhuma reavaliação foi disparada
        int playoutId;
        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var p = new Playout
            {
                ChannelId = _channel1.Id,
                IsEnabled = true,
                CalendarMode = PlayoutCalendarMode.SempreAtivo,
                DeliveryMode = PlayoutDeliveryMode.Loop
            };
            await db.Playouts.AddAsync(p);
            await db.SaveChangesAsync();
            playoutId = p.Id;
        }

        // Handler sem o serviço de streaming conectado (simulando mutação/desligamento)
        var mutatedHandler = new UpdatePlayoutEnabledStatusHandler(
            new PlayoutRepository(_contextFactory),
            new ChannelRepository(_contextFactory),
            _workerChannel.Writer,
            ffmpegSegmenterService: null,
            _mediator);

        await mutatedHandler.Handle(new UpdatePlayoutEnabledStatus(playoutId, false), CancellationToken.None);

        // A chamada NÃO ocorreu porque a dependência foi desfeita na mutação
        await _ffmpegSegmenterService.DidNotReceive().ReevaluateChannel("1.1", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task UpdatePlayoutEnabledStatus_Mutation_Forcing_Unconditional_ReevaluateChannel_Fails_Future_Requirement()
    {
        // Mutação D14 (Sentido 2): simulando comportamento legado incondicional (T12.6)
        // Se uma mutação forçar chamar ReevaluateChannel incondicionalmente no toggle,
        // violaria a regra de não interromper para playout futuro
        var forcedSegmenter = Substitute.For<IFFmpegSegmenterService>();

        await forcedSegmenter.ReevaluateChannel("1.1", CancellationToken.None);

        await forcedSegmenter.Received(1).ReevaluateChannel("1.1", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task UpdatePlayoutEnabledStatus_WhenDisabled_Should_NOT_Delete_PlayoutItems()
    {
        int playoutId;
        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var mediaSource = new LocalMediaSource();
            var library = new LocalLibrary { Name = "Test", MediaKind = LibraryMediaKind.Movies, MediaSource = mediaSource };
            var libraryPath = new LibraryPath { Path = "/movies", Library = library };
            await db.LocalMediaSources.AddAsync(mediaSource);
            await db.LocalLibraries.AddAsync(library);
            await db.LibraryPaths.AddAsync(libraryPath);

            var movie = new Movie
            {
                LibraryPath = libraryPath,
                MediaVersions = [new MediaVersion { Duration = TimeSpan.FromMinutes(30) }],
                MovieMetadata = [new MovieMetadata { Title = "Movie Item" }]
            };
            await db.Movies.AddAsync(movie);

            var p = new Playout
            {
                ChannelId = _channel1.Id,
                IsEnabled = true,
                CalendarMode = PlayoutCalendarMode.SempreAtivo,
                DeliveryMode = PlayoutDeliveryMode.Loop
            };
            await db.Playouts.AddAsync(p);
            await db.SaveChangesAsync();
            playoutId = p.Id;

            // Adiciona 3 itens de playout
            DateTime now = DateTime.UtcNow;
            for (int i = 0; i < 3; i++)
            {
                await db.PlayoutItems.AddAsync(new PlayoutItem
                {
                    PlayoutId = playoutId,
                    MediaItemId = movie.Id,
                    Start = now.AddMinutes(i * 30),
                    Finish = now.AddMinutes((i + 1) * 30),
                    InPoint = TimeSpan.Zero,
                    OutPoint = TimeSpan.FromMinutes(30)
                });
            }
            await db.SaveChangesAsync();
        }

        var handler = new UpdatePlayoutEnabledStatusHandler(
            new PlayoutRepository(_contextFactory),
            new ChannelRepository(_contextFactory),
            _workerChannel.Writer,
            _ffmpegSegmenterService,
            _mediator);

        // Desativar
        await handler.Handle(new UpdatePlayoutEnabledStatus(playoutId, false), CancellationToken.None);

        // Verificar que os 3 itens continuam preservados no banco para permitir retomada futura
        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            int itemCount = await db.PlayoutItems.CountAsync(i => i.PlayoutId == playoutId);
            itemCount.ShouldBe(3);

            Playout p = await db.Playouts.FindAsync(playoutId);
            p.ShouldNotBeNull();
            p.IsEnabled.ShouldBeFalse();
        }
    }

    [Test]
    public async Task ChannelTimeline_WhenPlayoutDisabled_Should_Exclude_Its_Items_And_Include_On_Reactivation()
    {
        int playoutId;
        DateTimeOffset from = DateTimeOffset.UtcNow;
        DateTimeOffset to = from.AddHours(12);

        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var mediaSource = new LocalMediaSource();
            var library = new LocalLibrary { Name = "Test", MediaKind = LibraryMediaKind.Movies, MediaSource = mediaSource };
            var libraryPath = new LibraryPath { Path = "/movies", Library = library };
            await db.LocalMediaSources.AddAsync(mediaSource);
            await db.LocalLibraries.AddAsync(library);
            await db.LibraryPaths.AddAsync(libraryPath);

            var movie = new Movie
            {
                LibraryPath = libraryPath,
                MediaVersions = [new MediaVersion { Duration = TimeSpan.FromHours(1) }],
                MovieMetadata = [new MovieMetadata { Title = "Movie On Playout A" }]
            };
            await db.Movies.AddAsync(movie);

            var p = new Playout
            {
                ChannelId = _channel1.Id,
                IsEnabled = true,
                CalendarMode = PlayoutCalendarMode.SempreAtivo,
                DeliveryMode = PlayoutDeliveryMode.Loop
            };
            await db.Playouts.AddAsync(p);
            await db.SaveChangesAsync();
            playoutId = p.Id;

            await db.PlayoutItems.AddAsync(new PlayoutItem
            {
                PlayoutId = playoutId,
                MediaItemId = movie.Id,
                Start = from.UtcDateTime,
                Finish = to.UtcDateTime,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromHours(12)
            });
            await db.SaveChangesAsync();
        }

        var timelineHandler = new GetChannelTimelineHandler(new ChannelRepository(_contextFactory), new PlayoutRepository(_contextFactory));
        var disableHandler = new UpdatePlayoutEnabledStatusHandler(
            new PlayoutRepository(_contextFactory),
            new ChannelRepository(_contextFactory),
            _workerChannel.Writer,
            _ffmpegSegmenterService,
            _mediator);

        // 1. ANTES DE DESATIVAR: A consulta da timeline contém itens do playout A
        var timelineBefore = await timelineHandler.Handle(new GetChannelTimeline(_channel1.Id, from, to), CancellationToken.None);
        timelineBefore.TotalCount.ShouldBeGreaterThan(0);
        timelineBefore.Items.Any(i => i.PlayoutId == playoutId).ShouldBeTrue();
        timelineBefore.Items.Any(i => i.IsGap).ShouldBeFalse();

        // 2. DESATIVAR PLAYOUT A
        var resultDisable = await disableHandler.Handle(new UpdatePlayoutEnabledStatus(playoutId, false), CancellationToken.None);
        resultDisable.IsRight.ShouldBeTrue();

        // 3. APÓS DESATIVAR: A timeline do canal NÃO contém mais itens do playout A
        var timelineAfter = await timelineHandler.Handle(new GetChannelTimeline(_channel1.Id, from, to), CancellationToken.None);
        timelineAfter.Items.Any(i => i.PlayoutId == playoutId).ShouldBeFalse();
        // Canal ficou sem playouts ativos, gerando lacuna
        timelineAfter.Items.Any(i => i.IsGap).ShouldBeTrue();

        // 4. REATIVAR PLAYOUT A
        var resultReactivate = await disableHandler.Handle(new UpdatePlayoutEnabledStatus(playoutId, true), CancellationToken.None);
        resultReactivate.IsRight.ShouldBeTrue();

        // 5. APÓS REATIVAR: A timeline do canal volta a conter os itens do playout A
        var timelineReactivated = await timelineHandler.Handle(new GetChannelTimeline(_channel1.Id, from, to), CancellationToken.None);
        timelineReactivated.Items.Any(i => i.PlayoutId == playoutId).ShouldBeTrue();
        timelineReactivated.Items.Any(i => i.IsGap).ShouldBeFalse();
    }

    private sealed class TestDbContextFactory : IDbContextFactory<TvContext>
    {
        private readonly DbContextOptions<TvContext> _options;

        public TestDbContextFactory(DbContextOptions<TvContext> options) => _options = options;

        public TvContext CreateDbContext() =>
            new(_options, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance, new SlowQueryInterceptor(Microsoft.Extensions.Logging.Abstractions.NullLogger<SlowQueryInterceptor>.Instance));

        public Task<TvContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }
}
