using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Application.Channels;
using ErsatzTV.Application.HDHR;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Hdhr;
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

namespace ErsatzTV.Tests.HDHR;

[TestFixture]
public class HDHRLineupFilterTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private IConfigElementRepository _configElementRepository;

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

        _configElementRepository = new ConfigElementRepository(_contextFactory);
    }

    [TearDown]
    public async Task TearDown()
    {
        await _connection.CloseAsync();
        await _connection.DisposeAsync();
    }

    [Test]
    public async Task UpdateAndGetHDHRChannelFilter_ShouldPersistSuccessfully()
    {
        var getHandler = new GetHDHRChannelFilterHandler(_configElementRepository);
        List<int> initialFilter = await getHandler.Handle(new GetHDHRChannelFilter(), CancellationToken.None);
        initialFilter.ShouldBeEmpty();

        var updateHandler = new UpdateHDHRChannelFilterHandler(_configElementRepository);
        var desiredIds = new List<int> { 1, 4, 9 };
        Either<BaseError, Unit> updateResult = await updateHandler.Handle(
            new UpdateHDHRChannelFilter(desiredIds),
            CancellationToken.None);
        updateResult.IsRight.ShouldBeTrue();

        List<int> updatedFilter = await getHandler.Handle(new GetHDHRChannelFilter(), CancellationToken.None);
        updatedFilter.ShouldBe(desiredIds);
    }

    [Test]
    public async Task GetChannelLineup_WhenFilterNotConfigured_ShouldReturnAllEnabledChannels()
    {
        var channelRepo = Substitute.For<IChannelRepository>();
        var channels = new List<Channel>
        {
            new(Guid.NewGuid()) { Id = 1, Number = "1.1", Name = "Channel 1", IsEnabled = true },
            new(Guid.NewGuid()) { Id = 2, Number = "2.1", Name = "Channel 2", IsEnabled = true },
            new(Guid.NewGuid()) { Id = 3, Number = "3.1", Name = "Channel 3", IsEnabled = false }
        };
        channelRepo.GetAll(Arg.Any<CancellationToken>()).Returns(Task.FromResult(channels));

        var handler = new GetChannelLineupHandler(channelRepo, _configElementRepository);

        List<LineupItem> lineup = await handler.Handle(
            new GetChannelLineup("http", "localhost:8409"),
            CancellationToken.None);

        lineup.Count.ShouldBe(2);
        lineup.Select(l => l.GuideName).ShouldBe(new[] { "Channel 1", "Channel 2" });
    }

    [Test]
    public async Task GetChannelLineup_WhenFilterConfigured_ShouldReturnOnlyConfiguredAndEnabledChannels()
    {
        var channelRepo = Substitute.For<IChannelRepository>();
        var channels = new List<Channel>
        {
            new(Guid.NewGuid()) { Id = 1, Number = "1.1", Name = "Channel 1", IsEnabled = true },
            new(Guid.NewGuid()) { Id = 2, Number = "2.1", Name = "Channel 2", IsEnabled = true },
            new(Guid.NewGuid()) { Id = 3, Number = "3.1", Name = "Channel 3", IsEnabled = false },
            new(Guid.NewGuid()) { Id = 4, Number = "4.1", Name = "Channel 4", IsEnabled = true }
        };
        channelRepo.GetAll(Arg.Any<CancellationToken>()).Returns(Task.FromResult(channels));

        // Configure filter to include channels 1, 3 (disabled), and 99 (non-existent)
        var updateHandler = new UpdateHDHRChannelFilterHandler(_configElementRepository);
        await updateHandler.Handle(new UpdateHDHRChannelFilter(new List<int> { 1, 3, 99 }), CancellationToken.None);

        var handler = new GetChannelLineupHandler(channelRepo, _configElementRepository);

        List<LineupItem> lineup = await handler.Handle(
            new GetChannelLineup("http", "localhost:8409"),
            CancellationToken.None);

        // Only channel 1 should be returned:
        // Channel 2 is not in filter
        // Channel 3 is in filter but disabled (IsEnabled = false)
        // Channel 4 is not in filter
        // Channel 99 does not exist
        lineup.Count.ShouldBe(1);
        lineup[0].GuideName.ShouldBe("Channel 1");
        lineup[0].GuideNumber.ShouldBe("1.1");
    }

    [Test]
    public async Task GetChannelLineup_DisabledChannelsMustBeExcludedEvenWhenMarkedInFilter()
    {
        var channelRepo = Substitute.For<IChannelRepository>();
        var channels = new List<Channel>
        {
            new(Guid.NewGuid()) { Id = 10, Number = "10.1", Name = "Disabled Channel", IsEnabled = false }
        };
        channelRepo.GetAll(Arg.Any<CancellationToken>()).Returns(Task.FromResult(channels));

        var updateHandler = new UpdateHDHRChannelFilterHandler(_configElementRepository);
        await updateHandler.Handle(new UpdateHDHRChannelFilter(new List<int> { 10 }), CancellationToken.None);

        var handler = new GetChannelLineupHandler(channelRepo, _configElementRepository);

        List<LineupItem> lineup = await handler.Handle(
            new GetChannelLineup("http", "localhost:8409"),
            CancellationToken.None);

        lineup.ShouldBeEmpty();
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
