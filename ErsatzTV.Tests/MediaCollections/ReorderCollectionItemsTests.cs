using System.Data.Common;
using System.Threading.Channels;
using ErsatzTV.Application;
using ErsatzTV.Application.MediaCollections;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Scheduling;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Scheduling;
using ErsatzTV.Core.Scheduling;
using ErsatzTV.Infrastructure;
using ErsatzTV.Infrastructure.Data;
using ErsatzTV.Infrastructure.Data.Repositories;
using LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NUnit.Framework;
using Shouldly;
using Testably.Abstractions.Testing;
using Channel = ErsatzTV.Core.Domain.Channel;

namespace ErsatzTV.Tests.MediaCollections;

[TestFixture]
public class ReorderCollectionItemsTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private MediaCollectionRepository _mediaCollectionRepository;
    private ChannelWriter<IBackgroundServiceRequest> _channel;
    private int _movieAId;
    private int _movieBId;
    private int _movieCId;
    private int _collectionId;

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

        var mediaSource = new LocalMediaSource();
        var library = new LocalLibrary
        {
            Name = "Test Movies",
            MediaKind = LibraryMediaKind.Movies,
            MediaSource = mediaSource
        };
        var libraryPath = new LibraryPath { Path = "/media/movies", Library = library };
        await dbContext.LocalMediaSources.AddAsync(mediaSource);
        await dbContext.LocalLibraries.AddAsync(library);
        await dbContext.LibraryPaths.AddAsync(libraryPath);
        await dbContext.SaveChangesAsync();

        // Movie A released in 2010
        var movieA = new Movie
        {
            LibraryPathId = libraryPath.Id,
            MovieMetadata = [new MovieMetadata { Title = "Movie A", ReleaseDate = new DateTime(2010, 1, 1) }],
            MediaVersions = [new MediaVersion { Duration = TimeSpan.FromHours(1), MediaFiles = [new MediaFile { Path = "/movies/a.mkv", PathHash = "hash-a" }] }]
        };
        // Movie B released in 2015
        var movieB = new Movie
        {
            LibraryPathId = libraryPath.Id,
            MovieMetadata = [new MovieMetadata { Title = "Movie B", ReleaseDate = new DateTime(2015, 1, 1) }],
            MediaVersions = [new MediaVersion { Duration = TimeSpan.FromHours(1), MediaFiles = [new MediaFile { Path = "/movies/b.mkv", PathHash = "hash-b" }] }]
        };
        // Movie C released in 2020 (latest chronological release date)
        var movieC = new Movie
        {
            LibraryPathId = libraryPath.Id,
            MovieMetadata = [new MovieMetadata { Title = "Movie C", ReleaseDate = new DateTime(2020, 1, 1) }],
            MediaVersions = [new MediaVersion { Duration = TimeSpan.FromHours(1), MediaFiles = [new MediaFile { Path = "/movies/c.mkv", PathHash = "hash-c" }] }]
        };

        await dbContext.Movies.AddRangeAsync(movieA, movieB, movieC);
        await dbContext.SaveChangesAsync();

        _movieAId = movieA.Id;
        _movieBId = movieB.Id;
        _movieCId = movieC.Id;

        var collection = new Collection
        {
            Name = "Test Collection",
            CollectionItems =
            [
                new CollectionItem { MediaItemId = _movieAId, OrderIndex = 0 },
                new CollectionItem { MediaItemId = _movieBId, OrderIndex = 1 },
                new CollectionItem { MediaItemId = _movieCId, OrderIndex = 2 }
            ]
        };

        await dbContext.Collections.AddAsync(collection);
        await dbContext.SaveChangesAsync();

        _collectionId = collection.Id;

        _mediaCollectionRepository = new MediaCollectionRepository(null, _contextFactory);
        _channel = Substitute.For<ChannelWriter<IBackgroundServiceRequest>>();
    }

    [TearDown]
    public async Task TearDown()
    {
        await _connection.DisposeAsync();
    }

    [Test]
    public async Task ReorderCollectionItems_From_ABC_To_CAB_Should_Persist_And_Builder_Should_Generate_In_That_Order()
    {
        // 1. Initial verification: order is [A, B, C]
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            Collection col = await dbContext.Collections
                .Include(c => c.CollectionItems)
                .SingleAsync(c => c.Id == _collectionId);

            col.CollectionItems.Single(ci => ci.MediaItemId == _movieAId).OrderIndex.ShouldBe(0);
            col.CollectionItems.Single(ci => ci.MediaItemId == _movieBId).OrderIndex.ShouldBe(1);
            col.CollectionItems.Single(ci => ci.MediaItemId == _movieCId).OrderIndex.ShouldBe(2);
        }

        // 2. Reorder [A, B, C] to [C, A, B] via ReorderCollectionItems command
        var handler = new ReorderCollectionItemsHandler(_contextFactory, _mediaCollectionRepository, _channel);
        Either<BaseError, Unit> result = await handler.Handle(
            new ReorderCollectionItems(_collectionId, [_movieCId, _movieAId, _movieBId]),
            CancellationToken.None);

        result.IsRight.ShouldBeTrue();

        // 3. Verify persistence in database: [C, A, B] with OrderIndex 0, 1, 2
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            Collection col = await dbContext.Collections
                .Include(c => c.CollectionItems)
                .SingleAsync(c => c.Id == _collectionId);

            col.CollectionItems.Single(ci => ci.MediaItemId == _movieCId).OrderIndex.ShouldBe(0);
            col.CollectionItems.Single(ci => ci.MediaItemId == _movieAId).OrderIndex.ShouldBe(1);
            col.CollectionItems.Single(ci => ci.MediaItemId == _movieBId).OrderIndex.ShouldBe(2);
        }

        // 4. Verify MediaCollectionRepository.GetItems returns items in order [C, A, B]
        List<MediaItem> loadedItems = await _mediaCollectionRepository.GetItems(_collectionId);
        loadedItems.Select(i => i.Id).ShouldBe([_movieCId, _movieAId, _movieBId]);

        // 5. Build playout with PlaybackOrder.Chronological and verify builder generates in order [C, A, B]
        var scheduleItems = new List<ProgramScheduleItem>
        {
            new ProgramScheduleItem
            {
                Id = 1,
                Index = 1,
                CollectionType = CollectionType.Collection,
                CollectionId = _collectionId,
                PlaybackOrder = PlaybackOrder.Chronological
            }
        };

        var schedule = new ProgramSchedule { Id = 1, Name = "Test Schedule", Items = scheduleItems };
        var channel = new Channel(Guid.Empty) { Id = 1, Name = "Test Channel", Number = "1" };
        var playout = new Playout
        {
            Id = 1,
            ScheduleKind = PlayoutScheduleKind.Classic,
            Channel = channel,
            ProgramSchedule = schedule,
            ProgramScheduleId = schedule.Id,
            Items = [],
            ProgramScheduleAnchors = [],
            ProgramScheduleAlternates = [],
            FillGroupIndices = []
        };

        var referenceData = new PlayoutReferenceData(
            playout.Channel,
            [],
            playout.ProgramSchedule,
            [],
            [],
            TimeSpan.Zero);

        IConfigElementRepository configRepo = Substitute.For<IConfigElementRepository>();
        ITelevisionRepository televisionRepo = Substitute.For<ITelevisionRepository>();
        IArtistRepository artistRepo = Substitute.For<IArtistRepository>();
        IMultiEpisodeShuffleCollectionEnumeratorFactory factory =
            Substitute.For<IMultiEpisodeShuffleCollectionEnumeratorFactory>();

        var builder = new PlayoutBuilder(
            configRepo,
            _mediaCollectionRepository,
            televisionRepo,
            artistRepo,
            factory,
            new MockFileSystem(),
            NullLogger<PlayoutBuilder>.Instance);

        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        Either<BaseError, PlayoutBuildResult> buildResult = await builder.Build(
            start,
            playout,
            referenceData,
            PlayoutBuildMode.Reset,
            CancellationToken.None);

        if (buildResult.IsLeft)
        {
            foreach (BaseError err in buildResult.LeftToSeq())
            {
                Assert.Fail($"Build failed with error: {err.Value}");
            }
        }

        // Even though Movie C has the latest release date (2020) and Movie A the earliest (2010),
        // PlaybackOrder.Chronological on a manual collection respects OrderIndex [C, A, B]
        PlayoutBuildResult playoutResult = buildResult.RightToSeq().Head();
        playoutResult.AddedItems.Count.ShouldBeGreaterThanOrEqualTo(3);
        var generatedItemIds = playoutResult.AddedItems.Take(3).Select(pi => pi.MediaItemId).ToList();
        generatedItemIds.ShouldBe([_movieCId, _movieAId, _movieBId]);
    }

    [Test]
    public async Task ReorderCollectionItems_With_Items_List_Constructor_Should_Work()
    {
        var items = new List<CollectionItemOrder>
        {
            new(_movieBId, 0),
            new(_movieCId, 1),
            new(_movieAId, 2)
        };

        var handler = new ReorderCollectionItemsHandler(_contextFactory, _mediaCollectionRepository, _channel);
        Either<BaseError, Unit> result = await handler.Handle(
            new ReorderCollectionItems(_collectionId, items),
            CancellationToken.None);

        result.IsRight.ShouldBeTrue();

        await using TvContext dbContext = _contextFactory.CreateDbContext();
        Collection col = await dbContext.Collections
            .Include(c => c.CollectionItems)
            .SingleAsync(c => c.Id == _collectionId);

        col.CollectionItems.Single(ci => ci.MediaItemId == _movieBId).OrderIndex.ShouldBe(0);
        col.CollectionItems.Single(ci => ci.MediaItemId == _movieCId).OrderIndex.ShouldBe(1);
        col.CollectionItems.Single(ci => ci.MediaItemId == _movieAId).OrderIndex.ShouldBe(2);
    }

    [Test]
    public async Task ReorderCollectionItems_Should_Fail_When_Collection_DoesNotExist()
    {
        var handler = new ReorderCollectionItemsHandler(_contextFactory, _mediaCollectionRepository, _channel);
        Either<BaseError, Unit> result = await handler.Handle(
            new ReorderCollectionItems(99999, [_movieAId, _movieBId]),
            CancellationToken.None);

        result.IsLeft.ShouldBeTrue();
    }

    [Test]
    public async Task ReorderCollectionItems_Should_Fail_When_Item_NotInCollection()
    {
        var handler = new ReorderCollectionItemsHandler(_contextFactory, _mediaCollectionRepository, _channel);
        Either<BaseError, Unit> result = await handler.Handle(
            new ReorderCollectionItems(_collectionId, [88888]),
            CancellationToken.None);

        result.IsLeft.ShouldBeTrue();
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
