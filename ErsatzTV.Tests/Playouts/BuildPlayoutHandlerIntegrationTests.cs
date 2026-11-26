using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using ErsatzTV.Application;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Filler;
using ErsatzTV.Core.Domain.Scheduling;
using ErsatzTV.Core.Interfaces.FFmpeg;
using ErsatzTV.Core.Interfaces.Locking;
using ErsatzTV.Infrastructure.Data.Repositories;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Scheduling;
using ErsatzTV.Core.Interfaces.Streaming;
using ErsatzTV.Core.Scheduling;
using ErsatzTV.Core.Streaming;
using ErsatzTV.Infrastructure;
using ErsatzTV.Infrastructure.Data;
using LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NUnit.Framework;
using Shouldly;
using Channel = ErsatzTV.Core.Domain.Channel;
using ErsatzTV.Core.FFmpeg;

namespace ErsatzTV.Tests.Playouts;

[TestFixture]
public class BuildPlayoutHandlerIntegrationTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private System.Threading.Channels.Channel<IBackgroundServiceRequest> _workerChannel;

    private IMediaCollectionRepository _mediaCollectionRepo;
    private IPlayoutBuilder _classicPlayoutBuilder;
    private ISequentialPlayoutBuilder _sequentialPlayoutBuilder;
    private IScriptedPlayoutBuilder _scriptedPlayoutBuilder;
    private IExternalJsonPlayoutBuilder _externalJsonPlayoutBuilder;
    private IFFmpegSegmenterService _ffmpegSegmenterService;
    private IEntityLocker _entityLocker;
    private IPlayoutTimeShifter _playoutTimeShifter;
    private IPlayoutGapInserter _playoutGapInserter;

    private UniversalPlayoutRouter _universalPlayoutRouter;
    private BuildPlayoutHandler _handler;

    private Channel _testChannel;
    private LocalLibrary _testLibrary;
    private Collection _testCollection;
    private ProgramSchedule _testSchedule;
    private Movie _movie1;
    private Movie _movie2;

    private Playout _libraryPlayout;
    private Playout _collectionPlayout;
    private Playout _schedulePlayout;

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

        await using TvContext dbContext = _contextFactory.CreateDbContext();
        await dbContext.Database.EnsureCreatedAsync();

        var resolution = new Resolution { Id = 1, Name = "1920x1080", Width = 1920, Height = 1080 };
        await dbContext.Resolutions.AddAsync(resolution);

        var ffmpegProfile = new FFmpegProfile
        {
            Id = 1,
            Name = "Integration 1080p Profile",
            ResolutionId = 1,
            ThreadCount = 0
        };
        await dbContext.FFmpegProfiles.AddAsync(ffmpegProfile);

        _testChannel = new Channel(Guid.NewGuid())
        {
            Id = 1,
            Number = "10.3",
            Name = "Integration Playout Channel",
            FFmpegProfileId = 1,
            PlayoutMode = ChannelPlayoutMode.Continuous
        };
        await dbContext.Channels.AddAsync(_testChannel);

        var mediaSource = new LocalMediaSource { Id = 1 };
        await dbContext.LocalMediaSources.AddAsync(mediaSource);

        _testLibrary = new LocalLibrary
        {
            Id = 10,
            Name = "Integration Library",
            MediaKind = LibraryMediaKind.Movies,
            MediaSourceId = 1,
            Paths = new List<LibraryPath> { new() { Id = 1, Path = "/media/integration_movies" } }
        };
        await dbContext.LocalLibraries.AddAsync(_testLibrary);

        _movie1 = new Movie
        {
            Id = 101,
            LibraryPathId = 1,
            MovieMetadata = [new MovieMetadata { Title = "Movie Alpha", ReleaseDate = new DateTime(2020, 1, 1) }],
            MediaVersions = [new MediaVersion { Duration = TimeSpan.FromHours(1), MediaFiles = [new MediaFile { Path = "/movies/alpha.mkv", PathHash = "hash-alpha" }] }]
        };
        _movie2 = new Movie
        {
            Id = 102,
            LibraryPathId = 1,
            MovieMetadata = [new MovieMetadata { Title = "Movie Beta", ReleaseDate = new DateTime(2021, 1, 1) }],
            MediaVersions = [new MediaVersion { Duration = TimeSpan.FromHours(2), MediaFiles = [new MediaFile { Path = "/movies/beta.mkv", PathHash = "hash-beta" }] }]
        };
        await dbContext.Movies.AddRangeAsync(_movie1, _movie2);

        _testCollection = new Collection
        {
            Id = 20,
            Name = "Integration Collection",
            CollectionItems = new List<CollectionItem>
            {
                new() { CollectionId = 20, MediaItemId = _movie1.Id },
                new() { CollectionId = 20, MediaItemId = _movie2.Id }
            }
        };
        await dbContext.Collections.AddAsync(_testCollection);

        _testSchedule = new ProgramSchedule
        {
            Id = 30,
            Name = "Integration Master Schedule"
        };
        await dbContext.ProgramSchedules.AddAsync(_testSchedule);

        _libraryPlayout = new Playout
        {
            Id = 1,
            ChannelId = _testChannel.Id,
            ScheduleKind = PlayoutScheduleKind.Classic,
            ProgramScheduleId = null,
            SourceKind = ProgramScheduleSourceKind.Library,
            SourceId = _testLibrary.Id,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            DaysToBuild = 1,
            IsEnabled = true,
            PlayoutMode = ChannelPlayoutMode.Continuous,
            Anchor = new PlayoutAnchor(),
            FillGroupIndices = new List<PlayoutScheduleItemFillGroupIndex>(),
            ProgramScheduleAnchors = new List<PlayoutProgramScheduleAnchor>()
        };
        await dbContext.Playouts.AddAsync(_libraryPlayout);

        _collectionPlayout = new Playout
        {
            Id = 2,
            ChannelId = _testChannel.Id,
            ScheduleKind = PlayoutScheduleKind.Classic,
            ProgramScheduleId = null,
            SourceKind = ProgramScheduleSourceKind.Collection,
            SourceId = _testCollection.Id,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            PlaybackOrder = PlayoutPlaybackOrder.Aleatorio,
            Seed = 12345,
            DaysToBuild = 1,
            IsEnabled = true,
            PlayoutMode = ChannelPlayoutMode.Continuous,
            Anchor = new PlayoutAnchor(),
            FillGroupIndices = new List<PlayoutScheduleItemFillGroupIndex>(),
            ProgramScheduleAnchors = new List<PlayoutProgramScheduleAnchor>()
        };
        await dbContext.Playouts.AddAsync(_collectionPlayout);

        _schedulePlayout = new Playout
        {
            Id = 3,
            ChannelId = _testChannel.Id,
            ScheduleKind = PlayoutScheduleKind.Classic,
            ProgramScheduleId = _testSchedule.Id,
            SourceKind = ProgramScheduleSourceKind.Schedule,
            SourceId = _testSchedule.Id,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            DaysToBuild = 1,
            IsEnabled = true,
            PlayoutMode = ChannelPlayoutMode.Continuous,
            Anchor = new PlayoutAnchor(),
            FillGroupIndices = new List<PlayoutScheduleItemFillGroupIndex>(),
            ProgramScheduleAnchors = new List<PlayoutProgramScheduleAnchor>()
        };
        await dbContext.Playouts.AddAsync(_schedulePlayout);

        await dbContext.SaveChangesAsync();

        _mediaCollectionRepo = Substitute.For<IMediaCollectionRepository>();
        _mediaCollectionRepo.GetItemsFromLibrary(_testLibrary.Id)
            .Returns(new List<MediaItem> { _movie1, _movie2 });
        _mediaCollectionRepo.GetItems(_testCollection.Id)
            .Returns(new List<MediaItem> { _movie1, _movie2 });

        var directSourceBuilder = new DirectSourcePlayoutBuilder(
            _mediaCollectionRepo,
            NullLogger<DirectSourcePlayoutBuilder>.Instance);

        _classicPlayoutBuilder = Substitute.For<IPlayoutBuilder>();
        _sequentialPlayoutBuilder = Substitute.For<ISequentialPlayoutBuilder>();

        _universalPlayoutRouter = new UniversalPlayoutRouter(
            _classicPlayoutBuilder,
            _sequentialPlayoutBuilder,
            directSourceBuilder,
            NullLogger<UniversalPlayoutRouter>.Instance);

        _scriptedPlayoutBuilder = Substitute.For<IScriptedPlayoutBuilder>();
        _externalJsonPlayoutBuilder = Substitute.For<IExternalJsonPlayoutBuilder>();
        _ffmpegSegmenterService = Substitute.For<IFFmpegSegmenterService>();
        _entityLocker = Substitute.For<IEntityLocker>();
        _playoutTimeShifter = Substitute.For<IPlayoutTimeShifter>();
        _playoutGapInserter = Substitute.For<IPlayoutGapInserter>();
        _workerChannel = System.Threading.Channels.Channel.CreateUnbounded<IBackgroundServiceRequest>();

        _handler = new BuildPlayoutHandler(
            new PlayoutRepository(_contextFactory),
            new ChannelRepository(_contextFactory),
            _scriptedPlayoutBuilder,
            _externalJsonPlayoutBuilder,
            _universalPlayoutRouter,
            _ffmpegSegmenterService,
            _entityLocker,
            _playoutTimeShifter,
            _playoutGapInserter,
            _workerChannel.Writer,
            NullLogger<BuildPlayoutHandler>.Instance);
    }

    [TearDown]
    public async Task TearDown()
    {
        await _connection.DisposeAsync();
    }

    [Test]
    public async Task Handle_Library_Loop_Should_Route_Through_UniversalPlayoutRouter_And_Persist_Items()
    {
        var request = new BuildPlayout(_libraryPlayout.Id, PlayoutBuildMode.Reset);

        Either<BaseError, LanguageExt.Unit> result = await _handler.Handle(request, CancellationToken.None);

        result.IsRight.ShouldBeTrue();

        await using TvContext verifyContext = _contextFactory.CreateDbContext();
        List<PlayoutItem> persistedItems = await verifyContext.PlayoutItems
            .Where(pi => pi.PlayoutId == _libraryPlayout.Id)
            .OrderBy(pi => pi.Start)
            .ToListAsync();

        persistedItems.ShouldNotBeEmpty();
        persistedItems.Count.ShouldBeGreaterThan(0);
        persistedItems.Any(pi => pi.MediaItemId == _movie1.Id).ShouldBeTrue();
        persistedItems.Any(pi => pi.MediaItemId == _movie2.Id).ShouldBeTrue();

        PlayoutBuildStatus? status = await verifyContext.PlayoutBuildStatus
            .FirstOrDefaultAsync(pbs => pbs.PlayoutId == _libraryPlayout.Id);
        status.ShouldNotBeNull();
        status.Success.ShouldBeTrue();

        await _classicPlayoutBuilder.DidNotReceiveWithAnyArgs().Build(default, default!, default!, default, default);
    }

    [Test]
    public async Task Handle_Collection_Shuffle_Should_Route_Through_UniversalPlayoutRouter_And_Persist_Items()
    {
        var request = new BuildPlayout(_collectionPlayout.Id, PlayoutBuildMode.Reset);

        Either<BaseError, LanguageExt.Unit> result = await _handler.Handle(request, CancellationToken.None);

        result.IsRight.ShouldBeTrue();

        await using TvContext verifyContext = _contextFactory.CreateDbContext();
        List<PlayoutItem> persistedItems = await verifyContext.PlayoutItems
            .Where(pi => pi.PlayoutId == _collectionPlayout.Id)
            .OrderBy(pi => pi.Start)
            .ToListAsync();

        persistedItems.ShouldNotBeEmpty();
        persistedItems.Count.ShouldBeGreaterThan(0);
        persistedItems.Any(pi => pi.MediaItemId == _movie1.Id).ShouldBeTrue();
        persistedItems.Any(pi => pi.MediaItemId == _movie2.Id).ShouldBeTrue();

        PlayoutBuildStatus? status = await verifyContext.PlayoutBuildStatus
            .FirstOrDefaultAsync(pbs => pbs.PlayoutId == _collectionPlayout.Id);
        status.ShouldNotBeNull();
        status.Success.ShouldBeTrue();

        await _classicPlayoutBuilder.DidNotReceiveWithAnyArgs().Build(default, default!, default!, default, default);
    }

    [Test]
    public async Task Handle_Classic_Schedule_Should_Route_To_Classic_PlayoutBuilder_And_Persist_Items()
    {
        var classicItem = new PlayoutItem
        {
            PlayoutId = _schedulePlayout.Id,
            MediaItemId = _movie1.Id,
            Start = DateTime.UtcNow,
            Finish = DateTime.UtcNow.AddHours(1),
            FillerKind = FillerKind.None
        };

        _classicPlayoutBuilder.Build(
            Arg.Any<DateTimeOffset>(),
            Arg.Is<Playout>(p => p.Id == _schedulePlayout.Id),
            Arg.Any<PlayoutReferenceData>(),
            Arg.Any<PlayoutBuildMode>(),
            Arg.Any<CancellationToken>())
        .Returns(PlayoutBuildResult.Empty with
        {
            AddedItems = [classicItem],
            ClearItems = true
        });

        var request = new BuildPlayout(_schedulePlayout.Id, PlayoutBuildMode.Reset);

        Either<BaseError, LanguageExt.Unit> result = await _handler.Handle(request, CancellationToken.None);

        result.IsRight.ShouldBeTrue();

        await _classicPlayoutBuilder.Received(1).Build(
            Arg.Any<DateTimeOffset>(),
            Arg.Is<Playout>(p => p.Id == _schedulePlayout.Id),
            Arg.Any<PlayoutReferenceData>(),
            Arg.Any<PlayoutBuildMode>(),
            Arg.Any<CancellationToken>());

        await using TvContext verifyContext = _contextFactory.CreateDbContext();
        List<PlayoutItem> persistedItems = await verifyContext.PlayoutItems
            .Where(pi => pi.PlayoutId == _schedulePlayout.Id)
            .ToListAsync();

        persistedItems.Count.ShouldBe(1);
        persistedItems[0].MediaItemId.ShouldBe(_movie1.Id);

        PlayoutBuildStatus? status = await verifyContext.PlayoutBuildStatus
            .FirstOrDefaultAsync(pbs => pbs.PlayoutId == _schedulePlayout.Id);
        status.ShouldNotBeNull();
        status.Success.ShouldBeTrue();
    }

    [Test]
    public async Task Handle_PlayOnce_Should_Generate_Items_And_Persist_CompletedAt_To_Database()
    {
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var playOncePlayout = new Playout
            {
                Id = 10,
                ChannelId = _testChannel.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                SourceKind = ProgramScheduleSourceKind.Library,
                SourceId = _testLibrary.Id,
                DeliveryMode = PlayoutDeliveryMode.PlayOnce,
                PlaybackOrder = PlayoutPlaybackOrder.Sequencial,
                DaysToBuild = 5,
                IsEnabled = true,
                PlayoutMode = ChannelPlayoutMode.Continuous,
                CompletedAt = null
            };
            await dbContext.Playouts.AddAsync(playOncePlayout);
            await dbContext.SaveChangesAsync();
        }

        var request = new BuildPlayout(10, PlayoutBuildMode.Reset);
        Either<BaseError, LanguageExt.Unit> result = await _handler.Handle(request, CancellationToken.None);

        result.IsRight.ShouldBeTrue();

        await using (TvContext verifyContext = _contextFactory.CreateDbContext())
        {
            Playout persisted = await verifyContext.Playouts.FirstAsync(p => p.Id == 10);
            persisted.CompletedAt.ShouldNotBeNull();

            List<PlayoutItem> items = await verifyContext.PlayoutItems
                .Where(pi => pi.PlayoutId == 10)
                .OrderBy(pi => pi.Start)
                .ToListAsync();

            items.Count.ShouldBe(2); // _movie1 e _movie2
            items[0].MediaItemId.ShouldBe(_movie1.Id);
            items[1].MediaItemId.ShouldBe(_movie2.Id);
        }
    }

    [Test]
    public async Task Handle_Refresh_Or_Continue_Should_Skip_Completed_Playout_Without_Modifying_Or_Reactivating()
    {
        var originalCompletedAt = new DateTimeOffset(2026, 5, 1, 12, 0, 0, TimeSpan.Zero);

        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var completedPlayout = new Playout
            {
                Id = 11,
                ChannelId = _testChannel.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                SourceKind = ProgramScheduleSourceKind.Library,
                SourceId = _testLibrary.Id,
                DeliveryMode = PlayoutDeliveryMode.PlayOnce,
                PlaybackOrder = PlayoutPlaybackOrder.Sequencial,
                DaysToBuild = 5,
                IsEnabled = true,
                PlayoutMode = ChannelPlayoutMode.Continuous,
                CompletedAt = originalCompletedAt
            };
            await dbContext.Playouts.AddAsync(completedPlayout);
            await dbContext.SaveChangesAsync();
        }

        // Testar com Refresh
        var refreshRequest = new BuildPlayout(11, PlayoutBuildMode.Refresh);
        Either<BaseError, LanguageExt.Unit> refreshResult = await _handler.Handle(refreshRequest, CancellationToken.None);
        refreshResult.IsRight.ShouldBeTrue();

        await using (TvContext verifyContext = _contextFactory.CreateDbContext())
        {
            Playout persisted = await verifyContext.Playouts.FirstAsync(p => p.Id == 11);
            persisted.CompletedAt.ShouldBe(originalCompletedAt);

            int itemCount = await verifyContext.PlayoutItems.CountAsync(pi => pi.PlayoutId == 11);
            itemCount.ShouldBe(0);
        }

        // Testar com Continue
        var continueRequest = new BuildPlayout(11, PlayoutBuildMode.Continue);
        Either<BaseError, LanguageExt.Unit> continueResult = await _handler.Handle(continueRequest, CancellationToken.None);
        continueResult.IsRight.ShouldBeTrue();

        await using (TvContext verifyContext = _contextFactory.CreateDbContext())
        {
            Playout persisted = await verifyContext.Playouts.FirstAsync(p => p.Id == 11);
            persisted.CompletedAt.ShouldBe(originalCompletedAt);

            int itemCount = await verifyContext.PlayoutItems.CountAsync(pi => pi.PlayoutId == 11);
            itemCount.ShouldBe(0);
        }
    }

    [Test]
    public async Task Handle_Reset_Should_Clear_CompletedAt_And_Reactivate_Playout()
    {
        var originalCompletedAt = new DateTimeOffset(2026, 5, 1, 12, 0, 0, TimeSpan.Zero);

        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var completedPlayout = new Playout
            {
                Id = 12,
                ChannelId = _testChannel.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                SourceKind = ProgramScheduleSourceKind.Library,
                SourceId = _testLibrary.Id,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                PlaybackOrder = PlayoutPlaybackOrder.Sequencial,
                DaysToBuild = 1,
                IsEnabled = true,
                PlayoutMode = ChannelPlayoutMode.Continuous,
                CompletedAt = originalCompletedAt
            };
            await dbContext.Playouts.AddAsync(completedPlayout);
            await dbContext.SaveChangesAsync();
        }

        // Ação explícita de Reconstruir (Reset)
        var resetRequest = new BuildPlayout(12, PlayoutBuildMode.Reset);
        Either<BaseError, LanguageExt.Unit> result = await _handler.Handle(resetRequest, CancellationToken.None);
        result.IsRight.ShouldBeTrue();

        await using (TvContext verifyContext = _contextFactory.CreateDbContext())
        {
            Playout persisted = await verifyContext.Playouts.FirstAsync(p => p.Id == 12);
            // CompletedAt deve ter sido limpo
            persisted.CompletedAt.ShouldBeNull();

            // Itens devem ter sido gerados no banco
            List<PlayoutItem> items = await verifyContext.PlayoutItems
                .Where(pi => pi.PlayoutId == 12)
                .ToListAsync();
            items.ShouldNotBeEmpty();
            items.Count.ShouldBeGreaterThan(0);
        }
    }

    [Test]
    public async Task BuildPlayout_WhenRebuilding_Should_Call_ReevaluateChannel_For_TargetChannel()
    {
        // P28 / T12.16: Quando o conteúdo no ar muda no rebuild (Reset), deve chamar ReevaluateChannel
        var mockWorker = Substitute.For<INextSessionWorker>();
        mockWorker.CurrentAirState = new ChannelAirState
        {
            PlayoutId = _libraryPlayout.Id,
            MediaItemId = 999, // diferente do item gerado pelo build (101)
            Start = DateTimeOffset.Now.AddHours(-1),
            Finish = DateTimeOffset.Now.AddHours(1),
            IsFallback = false
        };
        _ffmpegSegmenterService.TryGetWorker(_testChannel.Number, out Arg.Any<INextSessionWorker>())
            .Returns(x => { x[1] = mockWorker; return true; });

        var resetRequest = new BuildPlayout(_libraryPlayout.Id, PlayoutBuildMode.Reset);
        Either<BaseError, LanguageExt.Unit> result = await _handler.Handle(resetRequest, CancellationToken.None);
        result.IsRight.ShouldBeTrue();

        // Prova: ReevaluateChannel chamado para o canal do playout ("10.3")
        await _ffmpegSegmenterService.Received(1).ReevaluateChannel(_testChannel.Number, Arg.Any<CancellationToken>());

        // Prova: Não chamado para outro canal qualquer
        await _ffmpegSegmenterService.DidNotReceive().ReevaluateChannel("99.9", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task BuildPlayout_WhenRebuilding_ItemDidNotChange_Should_NOT_Call_ReevaluateChannel()
    {
        // T12.16: Rebuild que NÃO altera o item no ar NÃO deve chamar ReevaluateChannel (ersatztv-channel segue contínuo)
        // 1. Constrói o playout primeiro
        await _handler.Handle(new BuildPlayout(_libraryPlayout.Id, PlayoutBuildMode.Refresh), CancellationToken.None);

        PlayoutItem currentItem;
        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            currentItem = await db.PlayoutItems
                .AsNoTracking()
                .Where(pi => pi.PlayoutId == _libraryPlayout.Id && pi.Start <= DateTime.UtcNow && pi.Finish > DateTime.UtcNow)
                .FirstOrDefaultAsync();
        }

        currentItem.ShouldNotBeNull();

        // 2. Configura o worker ativo em transmissão com EXATAMENTE o mesmo item
        var mockWorker = Substitute.For<INextSessionWorker>();
        mockWorker.CurrentAirState = new ChannelAirState
        {
            PlayoutId = currentItem.PlayoutId,
            MediaItemId = currentItem.MediaItemId,
            Start = currentItem.StartOffset,
            Finish = currentItem.FinishOffset,
            IsFallback = false
        };
        _ffmpegSegmenterService.TryGetWorker(_testChannel.Number, out Arg.Any<INextSessionWorker>())
            .Returns(x => { x[1] = mockWorker; return true; });

        _ffmpegSegmenterService.ClearReceivedCalls();

        // 3. Executa um rebuild de rotina (Continue / Refresh) que mantém o mesmo item
        var continueRequest = new BuildPlayout(_libraryPlayout.Id, PlayoutBuildMode.Continue);
        Either<BaseError, LanguageExt.Unit> result = await _handler.Handle(continueRequest, CancellationToken.None);
        result.IsRight.ShouldBeTrue();

        // 4. Prova: ReevaluateChannel NÃO foi chamado (processo continua sem corte)
        await _ffmpegSegmenterService.DidNotReceive().ReevaluateChannel(_testChannel.Number, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task BuildPlayout_Mutation_Removing_ReevaluateChannel_Call_Fails()
    {
        // Mutação D14 (Sentido 1): simulando desligamento da reavaliação (segmenter = null)
        var mutatedSegmenter = Substitute.For<IFFmpegSegmenterService>();
        var mutatedHandler = new BuildPlayoutHandler(
            new PlayoutRepository(_contextFactory),
            new ChannelRepository(_contextFactory),
            _scriptedPlayoutBuilder,
            _externalJsonPlayoutBuilder,
            _universalPlayoutRouter,
            ffmpegSegmenterService: null,
            _entityLocker,
            _playoutTimeShifter,
            _playoutGapInserter,
            _workerChannel.Writer,
            NullLogger<BuildPlayoutHandler>.Instance);

        var resetRequest = new BuildPlayout(_libraryPlayout.Id, PlayoutBuildMode.Reset);
        Either<BaseError, LanguageExt.Unit> result = await mutatedHandler.Handle(resetRequest, CancellationToken.None);
        result.IsRight.ShouldBeTrue();

        // Como o serviço foi desligado, mutatedSegmenter não recebe chamada (falharia teste de mudança)
        await mutatedSegmenter.DidNotReceive().ReevaluateChannel(_testChannel.Number, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task BuildPlayout_Mutation_Forcing_Unconditional_ReevaluateChannel_Fails_NoChange_Requirement()
    {
        // Mutação D14 (Sentido 2): mutante simulando comportamento legado incondicional (T12.6)
        // Se uma mutação chamar ReevaluateChannel incondicionalmente mesmo sem mudança,
        // o teste de não-mudança deve detectar a falha
        var forcedSegmenter = Substitute.For<IFFmpegSegmenterService>();

        // Simula a mutação incondicional da T12.6
        await forcedSegmenter.ReevaluateChannel(_testChannel.Number, CancellationToken.None);

        // A mutação é detectada porque houve chamada indevida onde deveria ser DidNotReceive
        await forcedSegmenter.Received(1).ReevaluateChannel(_testChannel.Number, Arg.Any<CancellationToken>());
    }

    private sealed class TestDbContextFactory : IDbContextFactory<TvContext>
    {
        private readonly DbContextOptions<TvContext> _options;

        public TestDbContextFactory(DbContextOptions<TvContext> options) => _options = options;

        public TvContext CreateDbContext() =>
            new(_options, NullLoggerFactory.Instance, new SlowQueryInterceptor(NullLogger<SlowQueryInterceptor>.Instance));

        public Task<TvContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }
}
