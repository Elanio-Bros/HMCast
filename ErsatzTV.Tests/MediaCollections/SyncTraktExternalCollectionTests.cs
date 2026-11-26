using System.Data.Common;
using ErsatzTV.Application.MediaCollections;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Trakt;
using ErsatzTV.Core.Trakt;
using ErsatzTV.Infrastructure;
using ErsatzTV.Infrastructure.Data;
using LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Tests.MediaCollections;

[TestFixture]
public class SyncTraktExternalCollectionTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private ITraktApiClient _traktApiClient;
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

        // Seed sample local media library and items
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
    }

    [TearDown]
    public async Task TearDown()
    {
        await _connection.DisposeAsync();
    }

    [Test]
    public async Task SyncTraktExternalCollection_Should_Create_And_Update_ExternalCollection_With_Items()
    {
        // 1. Arrange initial simulated API response
        var initialInfo = new TraktCollectionInfo(
            "testuser",
            "my-favorites",
            "My Favorites",
            "A collection of my favorites",
            2,
            12345);

        var initialItems = new List<TraktItemWithGuids>
        {
            new(
                1,
                1,
                "The Matrix (1999)",
                "The Matrix",
                1999,
                0,
                0,
                TraktItemKind.Movie,
                ["imdb://tt0133093"]),
            new(
                2,
                2,
                "Breaking Bad S01E01",
                "Breaking Bad",
                2008,
                1,
                1,
                TraktItemKind.Episode,
                ["imdb://tt0903747"])
        };

        _traktApiClient.GetUserList("testuser", "my-favorites")
            .Returns(initialInfo);
        _traktApiClient.GetUserListItems("testuser", "my-favorites")
            .Returns(initialItems);

        var handler = new SyncTraktExternalCollectionHandler(
            _traktApiClient,
            new ErsatzTV.Infrastructure.Data.Repositories.MediaCollectionRepository(Substitute.For<ErsatzTV.Core.Interfaces.Search.ISearchIndex>(), _contextFactory),
            NullLogger<SyncTraktExternalCollectionHandler>.Instance);

        // 2. Act - Initial import (Create)
        var createCommand = SyncTraktExternalCollection.FromUserAndList("testuser", "my-favorites", syncFrequencyHours: 12);
        Either<BaseError, ExternalCollection> createResult = await handler.Handle(createCommand, CancellationToken.None);

        // 3. Assert initial import
        createResult.IsRight.ShouldBeTrue();
        ExternalCollection created = createResult.RightToSeq().Head();

        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            ExternalCollection? fromDb = await dbContext.ExternalCollections
                .Include(e => e.Collection)
                .ThenInclude(c => c.CollectionItems)
                .FirstOrDefaultAsync(e => e.Id == created.Id);

            fromDb.ShouldNotBeNull();
            fromDb.Provider.ShouldBe(ExternalCollectionProvider.Trakt);
            fromDb.ExternalId.ShouldBe("testuser/my-favorites");
            fromDb.Name.ShouldBe("My Favorites");
            fromDb.Description.ShouldBe("A collection of my favorites");
            fromDb.SyncFrequencyHours.ShouldBe(12);
            fromDb.AutoSync.ShouldBeTrue();
            fromDb.LastSync.ShouldNotBeNull();
            fromDb.LastSyncResult.ShouldBe("Success");
            fromDb.ItemCount.ShouldBe(2);

            fromDb.Collection.ShouldNotBeNull();
            fromDb.Collection.CollectionItems.Count.ShouldBe(2);
            fromDb.Collection.CollectionItems.ShouldContain(ci => ci.MediaItemId == _movieId && ci.OrderIndex == 1);
            fromDb.Collection.CollectionItems.ShouldContain(ci => ci.MediaItemId == _episodeId && ci.OrderIndex == 2);
        }

        // 4. Arrange updated simulated API response (renamed list, removed episode, updated description)
        var updatedInfo = new TraktCollectionInfo(
            "testuser",
            "my-favorites",
            "My Favorites - Updated",
            "Updated list description",
            1,
            12345);

        var updatedItems = new List<TraktItemWithGuids>
        {
            new(
                1,
                1,
                "The Matrix (1999)",
                "The Matrix",
                1999,
                0,
                0,
                TraktItemKind.Movie,
                ["imdb://tt0133093"])
        };

        _traktApiClient.GetUserList("testuser", "my-favorites")
            .Returns(updatedInfo);
        _traktApiClient.GetUserListItems("testuser", "my-favorites")
            .Returns(updatedItems);

        // 5. Act - Second import (Update)
        var updateCommand = new SyncTraktExternalCollection(
            "https://trakt.tv/users/testuser/lists/my-favorites",
            SyncFrequencyHours: 48,
            AutoSync: false);

        Either<BaseError, ExternalCollection> updateResult = await handler.Handle(updateCommand, CancellationToken.None);

        // 6. Assert update
        updateResult.IsRight.ShouldBeTrue();
        ExternalCollection updated = updateResult.RightToSeq().Head();
        updated.Id.ShouldBe(created.Id);

        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            ExternalCollection? fromDb = await dbContext.ExternalCollections
                .Include(e => e.Collection)
                .ThenInclude(c => c.CollectionItems)
                .FirstOrDefaultAsync(e => e.Id == created.Id);

            fromDb.ShouldNotBeNull();
            fromDb.Id.ShouldBe(created.Id);
            fromDb.Name.ShouldBe("My Favorites - Updated");
            fromDb.Description.ShouldBe("Updated list description");
            fromDb.SyncFrequencyHours.ShouldBe(48);
            fromDb.AutoSync.ShouldBeFalse();
            fromDb.LastSync.ShouldNotBeNull();
            fromDb.LastSyncResult.ShouldBe("Success");
            fromDb.ItemCount.ShouldBe(1);

            fromDb.Collection.ShouldNotBeNull();
            fromDb.Collection.CollectionItems.Count.ShouldBe(1);
            fromDb.Collection.CollectionItems.ShouldContain(ci => ci.MediaItemId == _movieId && ci.OrderIndex == 1);
            fromDb.Collection.CollectionItems.ShouldNotContain(ci => ci.MediaItemId == _episodeId);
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
