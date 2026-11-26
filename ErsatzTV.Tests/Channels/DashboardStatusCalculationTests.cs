using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Application.Channels.Queries;
using ErsatzTV.Core.Domain;
using ErsatzTV.Infrastructure;
using ErsatzTV.Infrastructure.Data;
using ErsatzTV.Infrastructure.Data.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Shouldly;
using DomainChannel = ErsatzTV.Core.Domain.Channel;

namespace ErsatzTV.Tests.Channels;

[TestFixture]
public class DashboardStatusCalculationTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private int _libraryPathId;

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
            Name = "Default 1080p Profile",
            ResolutionId = 1,
            ThreadCount = 0
        };
        await dbContext.FFmpegProfiles.AddAsync(ffmpegProfile);

        var mediaSource = new LocalMediaSource();
        var library = new LocalLibrary
        {
            Name = "Movies Lib",
            MediaKind = LibraryMediaKind.Movies,
            MediaSource = mediaSource
        };
        var libraryPath = new LibraryPath { Path = "/media/movies", Library = library };

        await dbContext.LocalMediaSources.AddAsync(mediaSource);
        await dbContext.LocalLibraries.AddAsync(library);
        await dbContext.LibraryPaths.AddAsync(libraryPath);

        await dbContext.SaveChangesAsync();
        _libraryPathId = libraryPath.Id;
    }

    [TearDown]
    public async Task TearDown()
    {
        await _connection.DisposeAsync();
    }

    [Test]
    public async Task Handle_WhenChannelIsOnAirWithRunningItem_ShouldHaveIsOnAirTrueAndItemTitles()
    {
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var channel = new DomainChannel(Guid.NewGuid())
            {
                Id = 1,
                Number = "1.1",
                Name = "On Air TV",
                FFmpegProfileId = 1,
                Mode = ChannelMode.Television,
                IsEnabled = true
            };
            await dbContext.Channels.AddAsync(channel);

            var playout = new Playout
            {
                Id = 1,
                ChannelId = 1,
                IsEnabled = true
            };
            await dbContext.Playouts.AddAsync(playout);

            var movieCurrent = new Movie
            {
                Id = 10,
                LibraryPathId = _libraryPathId,
                MediaVersions = new List<MediaVersion> { new() { Duration = TimeSpan.FromMinutes(60) } },
                MovieMetadata = new List<MovieMetadata> { new() { Title = "Live Movie Broadcast" } }
            };

            var movieNext = new Movie
            {
                Id = 11,
                LibraryPathId = _libraryPathId,
                MediaVersions = new List<MediaVersion> { new() { Duration = TimeSpan.FromMinutes(90) } },
                MovieMetadata = new List<MovieMetadata> { new() { Title = "Upcoming Next Movie" } }
            };
            await dbContext.Movies.AddRangeAsync(movieCurrent, movieNext);

            DateTime utcNow = DateTime.UtcNow;
            var currentItem = new PlayoutItem
            {
                Id = 1,
                PlayoutId = 1,
                MediaItemId = 10,
                Start = utcNow.AddMinutes(-30),
                Finish = utcNow.AddMinutes(30)
            };

            var nextItem = new PlayoutItem
            {
                Id = 2,
                PlayoutId = 1,
                MediaItemId = 11,
                Start = utcNow.AddMinutes(30),
                Finish = utcNow.AddMinutes(120)
            };
            await dbContext.PlayoutItems.AddRangeAsync(currentItem, nextItem);

            await dbContext.SaveChangesAsync();
        }

        var handler = new GetBroadcastDashboardHandler(new ChannelRepository(_contextFactory));
        BroadcastDashboardModel result = await handler.Handle(new GetBroadcastDashboard(), CancellationToken.None);

        result.Channels.Count.ShouldBe(1);
        BroadcastDashboardChannelItem channelResult = result.Channels[0];
        channelResult.ChannelId.ShouldBe(1);
        channelResult.IsEnabled.ShouldBeTrue();
        channelResult.IsOnAir.ShouldBeTrue();
        channelResult.CurrentItemTitle.ShouldBe("Live Movie Broadcast");
        channelResult.NextItemTitle.ShouldBe("Upcoming Next Movie");
        channelResult.ProgressPercentage.ShouldBeInRange(40.0, 60.0);
    }

    [Test]
    public async Task Handle_WhenChannelIsInPreCacheWithoutRunningItem_ShouldHavePreCacheAndIsOnAirFalse()
    {
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var channel = new DomainChannel(Guid.NewGuid())
            {
                Id = 2,
                Number = "2.1",
                Name = "Zero Delay Channel",
                FFmpegProfileId = 1,
                Mode = ChannelMode.Television,
                IsEnabled = true,
                IdleBehavior = ChannelIdleBehavior.PreCache
            };
            await dbContext.Channels.AddAsync(channel);
            await dbContext.SaveChangesAsync();
        }

        var handler = new GetBroadcastDashboardHandler(new ChannelRepository(_contextFactory));
        BroadcastDashboardModel result = await handler.Handle(new GetBroadcastDashboard(), CancellationToken.None);

        result.Channels.Count.ShouldBe(1);
        BroadcastDashboardChannelItem channelResult = result.Channels[0];
        channelResult.ChannelId.ShouldBe(2);
        channelResult.IsEnabled.ShouldBeTrue();
        channelResult.IdleBehavior.ShouldBe(ChannelIdleBehavior.PreCache);
        channelResult.IsOnAir.ShouldBeFalse();
        channelResult.CurrentItemTitle.ShouldBeEmpty();
        channelResult.NextItemTitle.ShouldBeEmpty();
    }

    [Test]
    public async Task Handle_WhenChannelIsOffline_ShouldHaveIsOnAirFalseAndPreCacheZero()
    {
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var channel = new DomainChannel(Guid.NewGuid())
            {
                Id = 3,
                Number = "3.1",
                Name = "Disabled Channel",
                FFmpegProfileId = 1,
                Mode = ChannelMode.Television,
                IsEnabled = false,
                IdleBehavior = ChannelIdleBehavior.StopOnDisconnect
            };
            await dbContext.Channels.AddAsync(channel);
            await dbContext.SaveChangesAsync();
        }

        var handler = new GetBroadcastDashboardHandler(new ChannelRepository(_contextFactory));
        BroadcastDashboardModel result = await handler.Handle(new GetBroadcastDashboard(), CancellationToken.None);

        result.Channels.Count.ShouldBe(1);
        BroadcastDashboardChannelItem channelResult = result.Channels[0];
        channelResult.ChannelId.ShouldBe(3);
        channelResult.IsEnabled.ShouldBeFalse();
        channelResult.IdleBehavior.ShouldBe(ChannelIdleBehavior.StopOnDisconnect);
        channelResult.IsOnAir.ShouldBeFalse();
    }

    [Test]
    public async Task Handle_TelemetryCounts_ShouldAccuratelyReflectDatabaseState()
    {
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            // 3 Channels: 2 enabled (1 with IdleBehavior == PreCache, 1 with StopOnDisconnect), 1 disabled
            var ch1 = new DomainChannel(Guid.NewGuid())
            {
                Id = 1,
                Number = "1",
                Name = "Ch 1",
                FFmpegProfileId = 1,
                IsEnabled = true,
                IdleBehavior = ChannelIdleBehavior.StopOnDisconnect
            };
            var ch2 = new DomainChannel(Guid.NewGuid())
            {
                Id = 2,
                Number = "2",
                Name = "Ch 2",
                FFmpegProfileId = 1,
                IsEnabled = true,
                IdleBehavior = ChannelIdleBehavior.PreCache
            };
            var ch3 = new DomainChannel(Guid.NewGuid())
            {
                Id = 3,
                Number = "3",
                Name = "Ch 3",
                FFmpegProfileId = 1,
                IsEnabled = false,
                IdleBehavior = ChannelIdleBehavior.StopOnDisconnect
            };
            await dbContext.Channels.AddRangeAsync(ch1, ch2, ch3);

            // 2 Playouts: 1 enabled, 1 disabled
            var p1 = new Playout { Id = 1, ChannelId = 1, IsEnabled = true };
            var p2 = new Playout { Id = 2, ChannelId = 3, IsEnabled = false };
            await dbContext.Playouts.AddRangeAsync(p1, p2);

            // Media items with versions totaling 5.5 hours (2h + 3.5h)
            var movie1 = new Movie
            {
                Id = 20,
                LibraryPathId = _libraryPathId,
                MediaVersions = new List<MediaVersion> { new() { Duration = TimeSpan.FromHours(2) } }
            };
            var movie2 = new Movie
            {
                Id = 21,
                LibraryPathId = _libraryPathId,
                MediaVersions = new List<MediaVersion> { new() { Duration = TimeSpan.FromHours(3.5) } }
            };
            await dbContext.Movies.AddRangeAsync(movie1, movie2);

            await dbContext.SaveChangesAsync();
        }

        var handler = new GetBroadcastDashboardHandler(new ChannelRepository(_contextFactory));
        BroadcastDashboardModel result = await handler.Handle(new GetBroadcastDashboard(), CancellationToken.None);

        result.TotalChannelsCount.ShouldBe(3);
        result.ActiveChannelsCount.ShouldBe(2);
        result.ActivePlayoutsCount.ShouldBe(1);
        result.PreCacheChannelsCount.ShouldBe(1);
        result.TotalLibraryHours.ShouldBe(5.5);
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
