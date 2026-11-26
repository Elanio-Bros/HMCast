using System.Data.Common;
using ErsatzTV.Application.MediaCollections;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Trakt;
using ErsatzTV.Core.Trakt;
using ErsatzTV.Infrastructure;
using ErsatzTV.Infrastructure.Data;
using LanguageExt;
using MediatR;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Tests.MediaCollections;

[TestFixture]
public class ExternalCollectionSyncTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private ITraktApiClient _traktApiClient;
    private IMediator _mediator;
    private SyncTraktExternalCollectionHandler _syncTraktHandler;
    private ForceSyncExternalCollectionHandler _forceSyncHandler;
    private int _movieId;
    private int _episodeId;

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

        // Seed dados de mídia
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

        var movie = new Movie
        {
            LibraryPathId = libraryPath.Id,
            MovieMetadata =
            [
                new MovieMetadata
                {
                    Title = "The Matrix",
                    Year = 1999,
                    Guids = [new MetadataGuid { Guid = "imdb://tt0133093" }]
                }
            ]
        };

        var show = new Show
        {
            LibraryPathId = libraryPath.Id,
            ShowMetadata = [new ShowMetadata { Title = "Breaking Bad", Year = 2008 }]
        };

        await dbContext.Movies.AddAsync(movie);
        await dbContext.Shows.AddAsync(show);
        await dbContext.SaveChangesAsync();

        var season = new Season
        {
            ShowId = show.Id,
            SeasonNumber = 1,
            LibraryPathId = libraryPath.Id
        };
        await dbContext.Seasons.AddAsync(season);
        await dbContext.SaveChangesAsync();

        var episode = new Episode
        {
            SeasonId = season.Id,
            LibraryPathId = libraryPath.Id,
            EpisodeMetadata =
            [
                new EpisodeMetadata
                {
                    EpisodeNumber = 1,
                    Title = "Pilot",
                    Guids = [new MetadataGuid { Guid = "imdb://tt0903747" }]
                }
            ]
        };

        await dbContext.Episodes.AddAsync(episode);
        await dbContext.SaveChangesAsync();

        _movieId = movie.Id;
        _episodeId = episode.Id;

        _traktApiClient = Substitute.For<ITraktApiClient>();

        var repo = new ErsatzTV.Infrastructure.Data.Repositories.MediaCollectionRepository(Substitute.For<ErsatzTV.Core.Interfaces.Search.ISearchIndex>(), _contextFactory);
        _syncTraktHandler = new SyncTraktExternalCollectionHandler(
            _traktApiClient,
            repo,
            NullLogger<SyncTraktExternalCollectionHandler>.Instance);

        _mediator = Substitute.For<IMediator>();

        _forceSyncHandler = new ForceSyncExternalCollectionHandler(
            repo,
            _mediator,
            NullLogger<ForceSyncExternalCollectionHandler>.Instance);

        _mediator.Send(Arg.Any<SyncTraktExternalCollection>(), Arg.Any<CancellationToken>())
            .Returns(callInfo => _syncTraktHandler.Handle(
                callInfo.Arg<SyncTraktExternalCollection>(),
                callInfo.Arg<CancellationToken>()));

        _mediator.Send(Arg.Any<ForceSyncExternalCollection>(), Arg.Any<CancellationToken>())
            .Returns(callInfo => _forceSyncHandler.Handle(
                callInfo.Arg<ForceSyncExternalCollection>(),
                callInfo.Arg<CancellationToken>()));
    }

    [TearDown]
    public async Task TearDown()
    {
        await _connection.DisposeAsync();
    }

    [Test]
    public async Task ForceSync_With_Fake_Provider_Should_Create_And_Update_Items()
    {
        // 1. Arrange - Seed external collection existente no banco
        int externalCollectionId;
        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var ec = new ExternalCollection
            {
                Provider = ExternalCollectionProvider.Trakt,
                ExternalId = "testuser/my-favorites",
                Url = "https://trakt.tv/users/testuser/lists/my-favorites",
                Name = "My Favorites Pending",
                AutoSync = true,
                SyncFrequencyHours = 12,
                LastSync = null,
                LastSyncResult = null
            };
            await db.ExternalCollections.AddAsync(ec);
            await db.SaveChangesAsync();
            externalCollectionId = ec.Id;
        }

        // Mock fake inicial com 2 itens
        var initialInfo = new TraktCollectionInfo(
            "testuser",
            "my-favorites",
            "My Favorites",
            "Initial desc",
            2,
            123);

        var initialItems = new List<TraktItemWithGuids>
        {
            new(1, 1, "The Matrix", "The Matrix", 1999, 0, 0, TraktItemKind.Movie, ["imdb://tt0133093"]),
            new(2, 2, "Breaking Bad S01E01", "Breaking Bad", 2008, 1, 1, TraktItemKind.Episode, ["imdb://tt0903747"])
        };

        _traktApiClient.GetUserList("testuser", "my-favorites").Returns(initialInfo);
        _traktApiClient.GetUserListItems("testuser", "my-favorites").Returns(initialItems);

        // 2. Act - Sincronização forçada
        Either<BaseError, ExternalCollection> sync1 = await _forceSyncHandler.Handle(
            new ForceSyncExternalCollection(externalCollectionId),
            CancellationToken.None);

        // 3. Assert - Itens criados e metadados gravados
        sync1.IsRight.ShouldBeTrue();
        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            ExternalCollection fromDb = await db.ExternalCollections
                .Include(e => e.Collection)
                .ThenInclude(c => c.CollectionItems)
                .FirstAsync(e => e.Id == externalCollectionId);

            fromDb.LastSync.ShouldNotBeNull();
            fromDb.LastSyncResult.ShouldBe("Success");
            fromDb.ItemCount.ShouldBe(2);
            fromDb.SyncFrequencyHours.ShouldBe(12);
            fromDb.AutoSync.ShouldBeTrue();
            fromDb.Collection.ShouldNotBeNull();
            fromDb.Collection.CollectionItems.Count.ShouldBe(2);
            fromDb.Collection.CollectionItems.ShouldContain(ci => ci.MediaItemId == _movieId && ci.OrderIndex == 1);
            fromDb.Collection.CollectionItems.ShouldContain(ci => ci.MediaItemId == _episodeId && ci.OrderIndex == 2);
        }

        // 4. Arrange - Atualização no fake provider (remove o episódio, deixa apenas filme)
        var updatedInfo = new TraktCollectionInfo(
            "testuser",
            "my-favorites",
            "My Favorites - Updated",
            "Updated desc",
            1,
            123);

        var updatedItems = new List<TraktItemWithGuids>
        {
            new(1, 1, "The Matrix", "The Matrix", 1999, 0, 0, TraktItemKind.Movie, ["imdb://tt0133093"])
        };

        _traktApiClient.GetUserList("testuser", "my-favorites").Returns(updatedInfo);
        _traktApiClient.GetUserListItems("testuser", "my-favorites").Returns(updatedItems);

        // 5. Act - Sincronização forçada de atualização
        Either<BaseError, ExternalCollection> sync2 = await _forceSyncHandler.Handle(
            new ForceSyncExternalCollection(externalCollectionId),
            CancellationToken.None);

        // 6. Assert - Itens atualizados (episódio removido)
        sync2.IsRight.ShouldBeTrue();
        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            ExternalCollection fromDb = await db.ExternalCollections
                .Include(e => e.Collection)
                .ThenInclude(c => c.CollectionItems)
                .FirstAsync(e => e.Id == externalCollectionId);

            fromDb.Name.ShouldBe("My Favorites - Updated");
            fromDb.LastSync.ShouldNotBeNull();
            fromDb.LastSyncResult.ShouldBe("Success");
            fromDb.ItemCount.ShouldBe(1);
            fromDb.Collection.CollectionItems.Count.ShouldBe(1);
            fromDb.Collection.CollectionItems.ShouldContain(ci => ci.MediaItemId == _movieId && ci.OrderIndex == 1);
            fromDb.Collection.CollectionItems.ShouldNotContain(ci => ci.MediaItemId == _episodeId);
        }
    }

    [Test]
    public async Task SyncDueExternalCollections_Should_Only_Sync_Due_Collections()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        DateTimeOffset overdueTime = now.AddHours(-25);
        DateTimeOffset recentTime = now.AddHours(-2);

        int idOverdue;
        int idNeverSynced;
        int idRecent;
        int idDisabled;

        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var col1 = new ExternalCollection
            {
                Provider = ExternalCollectionProvider.Trakt,
                ExternalId = "user/overdue",
                Url = "https://trakt.tv/users/user/lists/overdue",
                Name = "Overdue List",
                AutoSync = true,
                SyncFrequencyHours = 24,
                LastSync = overdueTime,
                LastSyncResult = "Success"
            };
            var col2 = new ExternalCollection
            {
                Provider = ExternalCollectionProvider.Trakt,
                ExternalId = "user/neversynced",
                Url = "https://trakt.tv/users/user/lists/neversynced",
                Name = "Never Synced List",
                AutoSync = true,
                SyncFrequencyHours = 12,
                LastSync = null,
                LastSyncResult = null
            };
            var col3 = new ExternalCollection
            {
                Provider = ExternalCollectionProvider.Trakt,
                ExternalId = "user/recent",
                Url = "https://trakt.tv/users/user/lists/recent",
                Name = "Recent List",
                AutoSync = true,
                SyncFrequencyHours = 24,
                LastSync = recentTime,
                LastSyncResult = "Success"
            };
            var col4 = new ExternalCollection
            {
                Provider = ExternalCollectionProvider.Trakt,
                ExternalId = "user/disabled",
                Url = "https://trakt.tv/users/user/lists/disabled",
                Name = "Disabled List",
                AutoSync = false,
                SyncFrequencyHours = 24,
                LastSync = overdueTime,
                LastSyncResult = "Success"
            };

            await db.ExternalCollections.AddRangeAsync(col1, col2, col3, col4);
            await db.SaveChangesAsync();

            idOverdue = col1.Id;
            idNeverSynced = col2.Id;
            idRecent = col3.Id;
            idDisabled = col4.Id;
        }

        // Configura fake provider para as coleções que serão sincronizadas
        _traktApiClient.GetUserList("user", "overdue")
            .Returns(new TraktCollectionInfo("user", "overdue", "Overdue List", "desc", 0, 1));
        _traktApiClient.GetUserListItems("user", "overdue")
            .Returns(new List<TraktItemWithGuids>());

        _traktApiClient.GetUserList("user", "neversynced")
            .Returns(new TraktCollectionInfo("user", "neversynced", "Never Synced List", "desc", 0, 2));
        _traktApiClient.GetUserListItems("user", "neversynced")
            .Returns(new List<TraktItemWithGuids>());

        var dueHandler = new SyncDueExternalCollectionsHandler(
            new ErsatzTV.Infrastructure.Data.Repositories.MediaCollectionRepository(Substitute.For<ErsatzTV.Core.Interfaces.Search.ISearchIndex>(), _contextFactory),
            _mediator,
            NullLogger<SyncDueExternalCollectionsHandler>.Instance);

        // Act
        Either<BaseError, List<ExternalCollection>> result = await dueHandler.Handle(
            new SyncDueExternalCollections(),
            CancellationToken.None);

        // Assert
        result.IsRight.ShouldBeTrue();
        List<ExternalCollection> syncedList = result.RightToSeq().Head();
        syncedList.Count.ShouldBe(2);
        syncedList.ShouldContain(c => c.Id == idOverdue);
        syncedList.ShouldContain(c => c.Id == idNeverSynced);

        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            ExternalCollection col1 = await db.ExternalCollections.FirstAsync(e => e.Id == idOverdue);
            ExternalCollection col2 = await db.ExternalCollections.FirstAsync(e => e.Id == idNeverSynced);
            ExternalCollection col3 = await db.ExternalCollections.FirstAsync(e => e.Id == idRecent);
            ExternalCollection col4 = await db.ExternalCollections.FirstAsync(e => e.Id == idDisabled);

            col1.LastSync.ShouldNotBe(overdueTime);
            col1.LastSync!.Value.ShouldBeGreaterThan(now.AddMinutes(-1));

            col2.LastSync.ShouldNotBeNull();
            col2.LastSync!.Value.ShouldBeGreaterThan(now.AddMinutes(-1));

            // col3 e col4 não foram sincronizadas
            col3.LastSync.ShouldBe(recentTime);
            col4.LastSync.ShouldBe(overdueTime);
        }
    }

    [Test]
    public async Task ForceSync_When_Api_Returns_Error_Should_Record_Failure()
    {
        int externalCollectionId;
        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var ec = new ExternalCollection
            {
                Provider = ExternalCollectionProvider.Trakt,
                ExternalId = "testuser/error-list",
                Url = "https://trakt.tv/users/testuser/lists/error-list",
                Name = "Error List",
                AutoSync = true,
                SyncFrequencyHours = 24,
                LastSync = null,
                LastSyncResult = null
            };
            await db.ExternalCollections.AddAsync(ec);
            await db.SaveChangesAsync();
            externalCollectionId = ec.Id;
        }

        _traktApiClient.GetUserList("testuser", "error-list")
            .Returns(BaseError.New("Trakt API 404: List not found"));

        DateTimeOffset beforeSync = DateTimeOffset.UtcNow;

        Either<BaseError, ExternalCollection> result = await _forceSyncHandler.Handle(
            new ForceSyncExternalCollection(externalCollectionId),
            CancellationToken.None);

        result.IsLeft.ShouldBeTrue();

        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            ExternalCollection fromDb = await db.ExternalCollections.FirstAsync(e => e.Id == externalCollectionId);
            fromDb.LastSync.ShouldNotBeNull();
            fromDb.LastSync!.Value.ShouldBeGreaterThanOrEqualTo(beforeSync);
            fromDb.LastSyncResult.ShouldContain("Trakt API 404");
        }
    }

    [Test]
    public async Task ForceSyncAllExternalCollections_Should_Sync_All_Collections()
    {
        int id1;
        int id2;

        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var col1 = new ExternalCollection
            {
                Provider = ExternalCollectionProvider.Trakt,
                ExternalId = "user/all1",
                Url = "https://trakt.tv/users/user/lists/all1",
                Name = "All 1",
                AutoSync = false,
                SyncFrequencyHours = 24,
                LastSync = null
            };
            var col2 = new ExternalCollection
            {
                Provider = ExternalCollectionProvider.Trakt,
                ExternalId = "user/all2",
                Url = "https://trakt.tv/users/user/lists/all2",
                Name = "All 2",
                AutoSync = false,
                SyncFrequencyHours = 24,
                LastSync = null
            };

            await db.ExternalCollections.AddRangeAsync(col1, col2);
            await db.SaveChangesAsync();
            id1 = col1.Id;
            id2 = col2.Id;
        }

        _traktApiClient.GetUserList("user", "all1")
            .Returns(new TraktCollectionInfo("user", "all1", "All 1", "desc", 0, 1));
        _traktApiClient.GetUserListItems("user", "all1")
            .Returns(new List<TraktItemWithGuids>());

        _traktApiClient.GetUserList("user", "all2")
            .Returns(new TraktCollectionInfo("user", "all2", "All 2", "desc", 0, 2));
        _traktApiClient.GetUserListItems("user", "all2")
            .Returns(new List<TraktItemWithGuids>());

        var allHandler = new ForceSyncAllExternalCollectionsHandler(
            new ErsatzTV.Infrastructure.Data.Repositories.MediaCollectionRepository(Substitute.For<ErsatzTV.Core.Interfaces.Search.ISearchIndex>(), _contextFactory),
            _mediator,
            NullLogger<ForceSyncAllExternalCollectionsHandler>.Instance);

        Either<BaseError, List<ExternalCollection>> result = await allHandler.Handle(
            new ForceSyncAllExternalCollections(),
            CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        List<ExternalCollection> list = result.RightToSeq().Head();
        list.Count.ShouldBe(2);

        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            ExternalCollection col1 = await db.ExternalCollections.FirstAsync(e => e.Id == id1);
            ExternalCollection col2 = await db.ExternalCollections.FirstAsync(e => e.Id == id2);

            col1.LastSync.ShouldNotBeNull();
            col1.LastSyncResult.ShouldBe("Success");
            col2.LastSync.ShouldNotBeNull();
            col2.LastSyncResult.ShouldBe("Success");
        }
    }

    [Test]
    public async Task ExternalCollectionSyncService_Worker_Should_Execute_And_Trigger_Sync()
    {
        using var systemStartup = new SystemStartup();
        var scopeFactory = Substitute.For<IServiceScopeFactory>();
        var scope = Substitute.For<IServiceScope>();
        var serviceProvider = Substitute.For<IServiceProvider>();

        scopeFactory.CreateScope().Returns(scope);
        scope.ServiceProvider.Returns(serviceProvider);
        serviceProvider.GetService(typeof(IMediator)).Returns(_mediator);

        var worker = new ErsatzTV.Services.ExternalCollectionSyncService(
            scopeFactory,
            systemStartup,
            NullLogger<ErsatzTV.Services.ExternalCollectionSyncService>.Instance,
            TimeSpan.FromMilliseconds(50),
            TimeSpan.Zero);

        using var cts = new CancellationTokenSource();
        Task workerTask = worker.StartAsync(cts.Token);

        systemStartup.DatabaseIsReady();

        await Task.Delay(100);

        await _mediator.Received().Send(Arg.Any<SyncDueExternalCollections>(), Arg.Any<CancellationToken>());

        await worker.StopAsync(CancellationToken.None);
        cts.Cancel();
        await workerTask;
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
