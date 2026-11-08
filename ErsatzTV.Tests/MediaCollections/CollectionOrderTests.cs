using System.Data.Common;
using System.Threading.Channels;
using ErsatzTV.Application;
using ErsatzTV.Application.MediaCards;
using ErsatzTV.Application.MediaCollections;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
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

namespace ErsatzTV.Tests.MediaCollections;

[TestFixture]
public class CollectionOrderTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private MediaCollectionRepository _mediaCollectionRepository;
    private IMediaSourceRepository _mediaSourceRepository;
    private ChannelWriter<IBackgroundServiceRequest> _channel;

    private int _itemAId;
    private int _itemBId;
    private int _itemCId;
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
            Name = "Movies Library",
            MediaKind = LibraryMediaKind.Movies,
            MediaSource = mediaSource
        };
        var libraryPath = new LibraryPath { Path = "/media/movies", Library = library };
        await dbContext.LocalMediaSources.AddAsync(mediaSource);
        await dbContext.LocalLibraries.AddAsync(library);
        await dbContext.LibraryPaths.AddAsync(libraryPath);
        await dbContext.SaveChangesAsync();

        var movieA = new Movie
        {
            LibraryPathId = libraryPath.Id,
            MovieMetadata = [new MovieMetadata { Title = "Movie A", SortTitle = "Movie A", ReleaseDate = new DateTime(2010, 1, 1) }],
            MediaVersions = [new MediaVersion { Duration = TimeSpan.FromHours(1), MediaFiles = [new MediaFile { Path = "/movies/a.mkv", PathHash = "hash-a" }] }]
        };
        var movieB = new Movie
        {
            LibraryPathId = libraryPath.Id,
            MovieMetadata = [new MovieMetadata { Title = "Movie B", SortTitle = "Movie B", ReleaseDate = new DateTime(2015, 1, 1) }],
            MediaVersions = [new MediaVersion { Duration = TimeSpan.FromHours(1), MediaFiles = [new MediaFile { Path = "/movies/b.mkv", PathHash = "hash-b" }] }]
        };
        var movieC = new Movie
        {
            LibraryPathId = libraryPath.Id,
            MovieMetadata = [new MovieMetadata { Title = "Movie C", SortTitle = "Movie C", ReleaseDate = new DateTime(2020, 1, 1) }],
            MediaVersions = [new MediaVersion { Duration = TimeSpan.FromHours(1), MediaFiles = [new MediaFile { Path = "/movies/c.mkv", PathHash = "hash-c" }] }]
        };

        await dbContext.Movies.AddRangeAsync(movieA, movieB, movieC);
        await dbContext.SaveChangesAsync();

        _itemAId = movieA.Id;
        _itemBId = movieB.Id;
        _itemCId = movieC.Id;

        // Cria a coleção inicial com 3 itens na ordem [A, B, C]
        var collection = new Collection
        {
            Name = "Manual Test Collection",
            UseCustomPlaybackOrder = true,
            CollectionItems =
            [
                new CollectionItem { MediaItemId = _itemAId, OrderIndex = 0, CustomIndex = 0 },
                new CollectionItem { MediaItemId = _itemBId, OrderIndex = 1, CustomIndex = 1 },
                new CollectionItem { MediaItemId = _itemCId, OrderIndex = 2, CustomIndex = 2 }
            ]
        };

        await dbContext.Collections.AddAsync(collection);
        await dbContext.SaveChangesAsync();

        _collectionId = collection.Id;

        _mediaCollectionRepository = new MediaCollectionRepository(null, _contextFactory);
        _mediaSourceRepository = Substitute.For<IMediaSourceRepository>();
        _mediaSourceRepository.GetAllJellyfin(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new List<JellyfinMediaSource>()));
        _mediaSourceRepository.GetAllEmby(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new List<EmbyMediaSource>()));
        _channel = Substitute.For<ChannelWriter<IBackgroundServiceRequest>>();
    }

    [TearDown]
    public async Task TearDown()
    {
        await _connection.DisposeAsync();
    }

    [Test]
    public async Task ReorderCollectionItems_From_ABC_To_CAB_Should_Persist_OrderIndex_In_Database()
    {
        // 1. Confirmar estado inicial: ordem [A, B, C]
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            Collection col = await dbContext.Collections
                .Include(c => c.CollectionItems)
                .SingleAsync(c => c.Id == _collectionId);

            col.CollectionItems.Single(ci => ci.MediaItemId == _itemAId).OrderIndex.ShouldBe(0);
            col.CollectionItems.Single(ci => ci.MediaItemId == _itemBId).OrderIndex.ShouldBe(1);
            col.CollectionItems.Single(ci => ci.MediaItemId == _itemCId).OrderIndex.ShouldBe(2);

            var initialOrder = col.CollectionItems.OrderBy(ci => ci.OrderIndex).Select(ci => ci.MediaItemId).ToList();
            initialOrder.ShouldBe([_itemAId, _itemBId, _itemCId]);
        }

        // 2. Reordenar para (C, A, B) via ReorderCollectionItems
        var handler = new ReorderCollectionItemsHandler(_contextFactory, _mediaCollectionRepository, _channel);
        Either<BaseError, Unit> result = await handler.Handle(
            new ReorderCollectionItems(_collectionId, [_itemCId, _itemAId, _itemBId]),
            CancellationToken.None);

        result.IsRight.ShouldBeTrue();

        // 3. Recarregar a coleção diretamente do banco de dados (novo DbContext) e validar [C, A, B]
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            Collection col = await dbContext.Collections
                .Include(c => c.CollectionItems)
                .SingleAsync(c => c.Id == _collectionId);

            col.CollectionItems.Single(ci => ci.MediaItemId == _itemCId).OrderIndex.ShouldBe(0);
            col.CollectionItems.Single(ci => ci.MediaItemId == _itemAId).OrderIndex.ShouldBe(1);
            col.CollectionItems.Single(ci => ci.MediaItemId == _itemBId).OrderIndex.ShouldBe(2);

            var persistedOrder = col.CollectionItems.OrderBy(ci => ci.OrderIndex).Select(ci => ci.MediaItemId).ToList();
            persistedOrder.ShouldBe([_itemCId, _itemAId, _itemBId]);
        }

        // 4. Confirmar que MediaCollectionRepository.GetItems retorna os itens na ordem [C, A, B]
        List<MediaItem> loadedItems = await _mediaCollectionRepository.GetItems(_collectionId);
        loadedItems.Select(i => i.Id).ShouldBe([_itemCId, _itemAId, _itemBId]);

        // 5. Confirmar que GetCollectionCardsHandler projeta os cards na ordem correta de CustomIndex
        var cardsHandler = new GetCollectionCardsHandler(_contextFactory, _mediaSourceRepository);
        Either<BaseError, CollectionCardResultsViewModel> cardsResult = await cardsHandler.Handle(
            new GetCollectionCards(_collectionId),
            CancellationToken.None);

        cardsResult.IsRight.ShouldBeTrue();
        CollectionCardResultsViewModel cards = cardsResult.RightToSeq().Head();

        var orderedCards = cards.MovieCards.OrderBy(m => m.CustomIndex).Select(m => m.MovieId).ToList();
        orderedCards.ShouldBe([_itemCId, _itemAId, _itemBId]);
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
