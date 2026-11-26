using System.Data.Common;
using ErsatzTV.Application.MediaCollections;
using ErsatzTV.Core.Domain;
using ErsatzTV.Infrastructure;
using ErsatzTV.Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Tests.MediaCollections;

[TestFixture]
public class GetPagedExternalCollectionsTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;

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

        await dbContext.ExternalCollections.AddRangeAsync(
            new ExternalCollection
            {
                Name = "Trakt Top Movies",
                ExternalId = "user1/top-movies",
                Url = "https://trakt.tv/users/user1/lists/top-movies",
                Provider = ExternalCollectionProvider.Trakt,
                ItemCount = 10,
                AutoSync = true,
                SyncFrequencyHours = 24
            },
            new ExternalCollection
            {
                Name = "Sci-Fi Favorites",
                ExternalId = "user2/scifi",
                Url = "https://trakt.tv/users/user2/lists/scifi",
                Provider = ExternalCollectionProvider.Trakt,
                ItemCount = 5,
                AutoSync = false,
                SyncFrequencyHours = 12
            },
            new ExternalCollection
            {
                Name = "Documentaries",
                ExternalId = "user1/docs",
                Url = "https://trakt.tv/users/user1/lists/docs",
                Provider = ExternalCollectionProvider.Trakt,
                ItemCount = 20,
                AutoSync = true,
                SyncFrequencyHours = 48
            });

        await dbContext.SaveChangesAsync();
    }

    [TearDown]
    public async Task TearDown()
    {
        await _connection.DisposeAsync();
    }

    [Test]
    public async Task GetPagedExternalCollections_Should_Return_Paged_Items()
    {
        var searchIndex = NSubstitute.Substitute.For<ErsatzTV.Core.Interfaces.Search.ISearchIndex>();
        var repo = new ErsatzTV.Infrastructure.Data.Repositories.MediaCollectionRepository(searchIndex, _contextFactory);
        var handler = new GetPagedExternalCollectionsHandler(repo);
        PagedExternalCollectionsViewModel result = await handler.Handle(
            new GetPagedExternalCollections(string.Empty, 0, 2),
            CancellationToken.None);

        result.TotalCount.ShouldBe(3);
        result.Page.Count.ShouldBe(2);
        result.Page[0].Name.ShouldBe("Documentaries");
        result.Page[1].Name.ShouldBe("Sci-Fi Favorites");
    }

    [Test]
    public async Task GetPagedExternalCollections_Should_Filter_By_Query()
    {
        var searchIndex = NSubstitute.Substitute.For<ErsatzTV.Core.Interfaces.Search.ISearchIndex>();
        var repo = new ErsatzTV.Infrastructure.Data.Repositories.MediaCollectionRepository(searchIndex, _contextFactory);
        var handler = new GetPagedExternalCollectionsHandler(repo);
        PagedExternalCollectionsViewModel result = await handler.Handle(
            new GetPagedExternalCollections("Sci-Fi", 0, 10),
            CancellationToken.None);

        result.TotalCount.ShouldBe(1);
        result.Page.Count.ShouldBe(1);
        result.Page[0].Name.ShouldBe("Sci-Fi Favorites");
        result.Page[0].ItemCount.ShouldBe(5);
        result.Page[0].ExternalId.ShouldBe("user2/scifi");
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
