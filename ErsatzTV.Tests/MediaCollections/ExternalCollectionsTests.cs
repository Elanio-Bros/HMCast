using System.Data.Common;
using ErsatzTV.Application.MediaCollections;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Search;
using ErsatzTV.Core.Interfaces.Trakt;
using ErsatzTV.Core.Trakt;
using ErsatzTV.Infrastructure;
using ErsatzTV.Infrastructure.Data;
using LanguageExt;
using MediatR;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NUnit.Framework;
using Shouldly;
using Unit = LanguageExt.Unit;

namespace ErsatzTV.Tests.MediaCollections;

[TestFixture]
public class ExternalCollectionsTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private ISearchTargets _searchTargets;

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
        _searchTargets = Substitute.For<ISearchTargets>();

        await using TvContext dbContext = _contextFactory.CreateDbContext();
        await dbContext.Database.EnsureCreatedAsync();
    }

    [TearDown]
    public async Task TearDown()
    {
        await _connection.DisposeAsync();
    }

    [Test]
    public async Task CreateExternalCollection_From_Url_Should_Persist_To_Database()
    {
        var handler = new CreateExternalCollectionHandler(new ErsatzTV.Infrastructure.Data.Repositories.MediaCollectionRepository(Substitute.For<ErsatzTV.Core.Interfaces.Search.ISearchIndex>(), _contextFactory), _searchTargets);
        var command = new CreateExternalCollection(
            "SciFi Classics",
            ExternalCollectionProvider.Trakt,
            "https://trakt.tv/users/movie_buff/lists/scifi-classics",
            SyncFrequencyHours: 12,
            AutoSync: true,
            Description: "Curated Sci-Fi list");

        Either<BaseError, ExternalCollectionViewModel> result = await handler.Handle(command, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        ExternalCollectionViewModel vm = result.RightToSeq().Head();
        vm.Name.ShouldBe("SciFi Classics");
        vm.Provider.ShouldBe(ExternalCollectionProvider.Trakt);
        vm.ExternalId.ShouldBe("movie_buff/scifi-classics");
        vm.Url.ShouldBe("https://trakt.tv/users/movie_buff/lists/scifi-classics");
        vm.SyncFrequencyHours.ShouldBe(12);
        vm.AutoSync.ShouldBeTrue();
        vm.CollectionId.ShouldNotBeNull();

        await using TvContext db = _contextFactory.CreateDbContext();
        ExternalCollection? fromDb = await db.ExternalCollections
            .Include(e => e.Collection)
            .FirstOrDefaultAsync(e => e.Id == vm.Id);

        fromDb.ShouldNotBeNull();
        fromDb.Name.ShouldBe("SciFi Classics");
        fromDb.ExternalId.ShouldBe("movie_buff/scifi-classics");
        fromDb.Collection.ShouldNotBeNull();
        fromDb.Collection.Name.ShouldBe("SciFi Classics");
        _searchTargets.Received().SearchTargetsChanged();
    }

    [Test]
    public async Task CreateExternalCollection_From_Shorthand_Slug_Should_Persist_To_Database()
    {
        var handler = new CreateExternalCollectionHandler(new ErsatzTV.Infrastructure.Data.Repositories.MediaCollectionRepository(Substitute.For<ErsatzTV.Core.Interfaces.Search.ISearchIndex>(), _contextFactory), _searchTargets);
        var command = new CreateExternalCollection(
            "Oscar Winners",
            ExternalCollectionProvider.Trakt,
            "cinema_fan/oscar-winners",
            SyncFrequencyHours: 48,
            AutoSync: false);

        Either<BaseError, ExternalCollectionViewModel> result = await handler.Handle(command, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        ExternalCollectionViewModel vm = result.RightToSeq().Head();
        vm.ExternalId.ShouldBe("cinema_fan/oscar-winners");
        vm.Url.ShouldBe("https://trakt.tv/users/cinema_fan/lists/oscar-winners");
        vm.SyncFrequencyHours.ShouldBe(48);
        vm.AutoSync.ShouldBeFalse();

        await using TvContext db = _contextFactory.CreateDbContext();
        ExternalCollection? fromDb = await db.ExternalCollections.FirstOrDefaultAsync(e => e.Id == vm.Id);
        fromDb.ShouldNotBeNull();
        fromDb.ExternalId.ShouldBe("cinema_fan/oscar-winners");
    }

    [Test]
    public async Task CreateExternalCollection_With_Invalid_Trakt_Url_Should_Fail()
    {
        var handler = new CreateExternalCollectionHandler(new ErsatzTV.Infrastructure.Data.Repositories.MediaCollectionRepository(Substitute.For<ErsatzTV.Core.Interfaces.Search.ISearchIndex>(), _contextFactory), _searchTargets);
        var command = new CreateExternalCollection(
            "Invalid List",
            ExternalCollectionProvider.Trakt,
            "https://invalid-url.com/something");

        Either<BaseError, ExternalCollectionViewModel> result = await handler.Handle(command, CancellationToken.None);

        result.IsLeft.ShouldBeTrue();
        BaseError error = result.LeftToSeq().Head();
        error.Value.ShouldContain("Invalid Trakt URL");
    }

    [Test]
    public async Task CreateExternalCollection_With_Duplicate_Name_Should_Fail()
    {
        var handler = new CreateExternalCollectionHandler(new ErsatzTV.Infrastructure.Data.Repositories.MediaCollectionRepository(Substitute.For<ErsatzTV.Core.Interfaces.Search.ISearchIndex>(), _contextFactory), _searchTargets);
        var command1 = new CreateExternalCollection(
            "Unique Name",
            ExternalCollectionProvider.Trakt,
            "user1/list1");

        var command2 = new CreateExternalCollection(
            "Unique Name",
            ExternalCollectionProvider.Trakt,
            "user2/list2");

        Either<BaseError, ExternalCollectionViewModel> result1 = await handler.Handle(command1, CancellationToken.None);
        result1.IsRight.ShouldBeTrue();

        Either<BaseError, ExternalCollectionViewModel> result2 = await handler.Handle(command2, CancellationToken.None);
        result2.IsLeft.ShouldBeTrue();
        result2.LeftToSeq().Head().Value.ShouldContain("already exists");
    }

    [Test]
    public async Task DeleteExternalCollection_Should_Remove_From_Database()
    {
        int externalCollectionId;
        int collectionId;

        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var coll = new Collection { Name = "To Delete", CollectionItems = [] };
            await db.Collections.AddAsync(coll);

            var ec = new ExternalCollection
            {
                Name = "To Delete",
                Provider = ExternalCollectionProvider.Trakt,
                ExternalId = "user/to-delete",
                Url = "https://trakt.tv/users/user/lists/to-delete",
                Collection = coll
            };
            await db.ExternalCollections.AddAsync(ec);
            await db.SaveChangesAsync();

            externalCollectionId = ec.Id;
            collectionId = coll.Id;
        }

        var handler = new DeleteExternalCollectionHandler(new ErsatzTV.Infrastructure.Data.Repositories.MediaCollectionRepository(Substitute.For<ErsatzTV.Core.Interfaces.Search.ISearchIndex>(), _contextFactory), _searchTargets);
        Either<BaseError, Unit> result = await handler.Handle(
            new DeleteExternalCollection(externalCollectionId),
            CancellationToken.None);

        result.IsRight.ShouldBeTrue();

        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            ExternalCollection? ec = await db.ExternalCollections.FirstOrDefaultAsync(e => e.Id == externalCollectionId);
            ec.ShouldBeNull();

            Collection? coll = await db.Collections.FirstOrDefaultAsync(c => c.Id == collectionId);
            coll.ShouldBeNull();
        }

        _searchTargets.Received().SearchTargetsChanged();
    }

    [Test]
    public async Task DeleteExternalCollection_NonExistent_Should_Return_Error()
    {
        var handler = new DeleteExternalCollectionHandler(new ErsatzTV.Infrastructure.Data.Repositories.MediaCollectionRepository(Substitute.For<ErsatzTV.Core.Interfaces.Search.ISearchIndex>(), _contextFactory), _searchTargets);
        Either<BaseError, Unit> result = await handler.Handle(
            new DeleteExternalCollection(9999),
            CancellationToken.None);

        result.IsLeft.ShouldBeTrue();
    }

    [Test]
    public async Task ForceSyncExternalCollection_Should_Invoke_T210_Sync_And_Update_LastSync_And_Result()
    {
        // 1. Arrange - Seed mídia local e coleção externa
        int externalCollectionId;
        int movieId;

        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var mediaSource = new LocalMediaSource();
            var library = new LocalLibrary
            {
                Name = "Test Movies",
                MediaKind = LibraryMediaKind.Movies,
                MediaSource = mediaSource
            };
            var libraryPath = new LibraryPath { Path = "/media/movies", Library = library };
            await db.LocalMediaSources.AddAsync(mediaSource);
            await db.LocalLibraries.AddAsync(library);
            await db.LibraryPaths.AddAsync(libraryPath);
            await db.SaveChangesAsync();

            var movie = new Movie
            {
                LibraryPathId = libraryPath.Id,
                MovieMetadata =
                [
                    new MovieMetadata
                    {
                        Title = "Inception",
                        Year = 2010,
                        Guids = [new MetadataGuid { Guid = "imdb://tt1375666" }]
                    }
                ]
            };
            await db.Movies.AddAsync(movie);

            var coll = new Collection { Name = "Mind Benders", CollectionItems = [] };
            await db.Collections.AddAsync(coll);

            var ec = new ExternalCollection
            {
                Name = "Mind Benders",
                Provider = ExternalCollectionProvider.Trakt,
                ExternalId = "cinephile/mind-benders",
                Url = "https://trakt.tv/users/cinephile/lists/mind-benders",
                SyncFrequencyHours = 24,
                AutoSync = true,
                Collection = coll
            };
            await db.ExternalCollections.AddAsync(ec);
            await db.SaveChangesAsync();

            externalCollectionId = ec.Id;
            movieId = movie.Id;
        }

        // 2. Setup mock de Trakt Api
        var traktApiClient = Substitute.For<ITraktApiClient>();
        var traktInfo = new TraktCollectionInfo(
            "cinephile",
            "mind-benders",
            "Mind Benders",
            "Mind bending movies",
            1,
            456);

        var traktItems = new List<TraktItemWithGuids>
        {
            new(1, 1, "Inception", "Inception", 2010, 0, 0, TraktItemKind.Movie, ["imdb://tt1375666"])
        };

        traktApiClient.GetUserList("cinephile", "mind-benders").Returns(traktInfo);
        traktApiClient.GetUserListItems("cinephile", "mind-benders").Returns(traktItems);

        // 3. Setup MediatR e Handlers
        var mediator = Substitute.For<IMediator>();
        var repo = new ErsatzTV.Infrastructure.Data.Repositories.MediaCollectionRepository(Substitute.For<ErsatzTV.Core.Interfaces.Search.ISearchIndex>(), _contextFactory);
        var syncTraktHandler = new SyncTraktExternalCollectionHandler(
            traktApiClient,
            repo,
            NullLogger<SyncTraktExternalCollectionHandler>.Instance);

        var forceSyncHandler = new ForceSyncExternalCollectionHandler(
            repo,
            mediator,
            NullLogger<ForceSyncExternalCollectionHandler>.Instance);

        mediator.Send(Arg.Any<SyncTraktExternalCollection>(), Arg.Any<CancellationToken>())
            .Returns(callInfo => syncTraktHandler.Handle(
                callInfo.Arg<SyncTraktExternalCollection>(),
                callInfo.Arg<CancellationToken>()));

        // 4. Act - Dispara ForceSyncExternalCollection
        Either<BaseError, ExternalCollection> syncResult = await forceSyncHandler.Handle(
            new ForceSyncExternalCollection(externalCollectionId),
            CancellationToken.None);

        // 5. Assert
        syncResult.IsRight.ShouldBeTrue();
        ExternalCollection synced = syncResult.RightToSeq().Head();
        synced.LastSync.ShouldNotBeNull();
        synced.LastSyncResult.ShouldBe("Success");
        synced.ItemCount.ShouldBe(1);

        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            ExternalCollection fromDb = await db.ExternalCollections
                .Include(e => e.Collection)
                .ThenInclude(c => c.CollectionItems)
                .FirstAsync(e => e.Id == externalCollectionId);

            fromDb.LastSync.ShouldNotBeNull();
            fromDb.LastSyncResult.ShouldBe("Success");
            fromDb.ItemCount.ShouldBe(1);
            fromDb.Collection.ShouldNotBeNull();
            fromDb.Collection.CollectionItems.Count.ShouldBe(1);
            fromDb.Collection.CollectionItems.First().MediaItemId.ShouldBe(movieId);
        }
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
