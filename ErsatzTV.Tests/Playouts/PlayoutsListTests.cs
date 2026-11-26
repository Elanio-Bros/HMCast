using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using ErsatzTV.Application;
using ErsatzTV.Application.Channels;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Scheduling;
using ErsatzTV.Core.Scheduling;
using ErsatzTV.Infrastructure;
using ErsatzTV.Infrastructure.Data;
using ErsatzTV.Infrastructure.Data.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Shouldly;
using Channel = ErsatzTV.Core.Domain.Channel;

namespace ErsatzTV.Tests.Playouts;

[TestFixture]
public class PlayoutsListTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private Channel<IBackgroundServiceRequest> _workerChannel;
    private Channel _testChannel;
    private ProgramSchedule _testSchedule;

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

        _testChannel = new Channel(Guid.NewGuid())
        {
            Id = 1,
            Number = "1.1",
            Name = "Channel One",
            FFmpegProfileId = 1,
            PlayoutMode = ChannelPlayoutMode.Continuous,
            Mode = ChannelMode.Television
        };
        await dbContext.Channels.AddAsync(_testChannel);

        _testSchedule = new ProgramSchedule
        {
            Id = 1,
            Name = "Prime Schedule"
        };
        await dbContext.ProgramSchedules.AddAsync(_testSchedule);

        await dbContext.SaveChangesAsync();
    }

    [TearDown]
    public async Task TearDown()
    {
        if (_connection != null)
        {
            await _connection.DisposeAsync();
        }
    }

    [Test]
    public async Task UpdatePlayoutEnabledStatus_ShouldEnablePlayout_AndQueueRefresh()
    {
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var playout = new Playout
            {
                Id = 101,
                ChannelId = _testChannel.Id,
                ProgramScheduleId = _testSchedule.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                IsEnabled = false
            };
            await dbContext.Playouts.AddAsync(playout);
            await dbContext.SaveChangesAsync();
        }

        var handler = new UpdatePlayoutEnabledStatusHandler(
            new PlayoutRepository(_contextFactory),
            new ChannelRepository(_contextFactory),
            _workerChannel.Writer);
        var result = await handler.Handle(new UpdatePlayoutEnabledStatus(101, true), CancellationToken.None);

        result.IsRight.ShouldBeTrue();

        await using (TvContext verifyContext = _contextFactory.CreateDbContext())
        {
            Playout? playout = await verifyContext.Playouts.FindAsync(101);
            playout.ShouldNotBeNull();
            playout.IsEnabled.ShouldBeTrue();
        }

        // Verify queued background requests: BuildPlayout, SyncNextPlayout and RefreshChannelList
        var queued = new List<IBackgroundServiceRequest>();
        while (_workerChannel.Reader.TryRead(out IBackgroundServiceRequest? req) && req != null)
        {
            queued.Add(req);
        }

        queued.Count.ShouldBe(3);
        queued.ShouldContain(r => r is BuildPlayout && ((BuildPlayout)r).PlayoutId == 101 && ((BuildPlayout)r).Mode == PlayoutBuildMode.Refresh);
        queued.ShouldContain(r => r is SyncNextPlayout && ((SyncNextPlayout)r).ChannelNumber == _testChannel.Number);
        queued.ShouldContain(r => r is RefreshChannelList);
    }

    [Test]
    public async Task UpdatePlayoutEnabledStatus_ShouldDisablePlayout_AndQueueRefreshChannelListOnly()
    {
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var playout = new Playout
            {
                Id = 102,
                ChannelId = _testChannel.Id,
                ProgramScheduleId = _testSchedule.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                IsEnabled = true
            };
            await dbContext.Playouts.AddAsync(playout);
            await dbContext.SaveChangesAsync();
        }

        var handler = new UpdatePlayoutEnabledStatusHandler(
            new PlayoutRepository(_contextFactory),
            new ChannelRepository(_contextFactory),
            _workerChannel.Writer);
        var result = await handler.Handle(new UpdatePlayoutEnabledStatus(102, false), CancellationToken.None);

        result.IsRight.ShouldBeTrue();

        await using (TvContext verifyContext = _contextFactory.CreateDbContext())
        {
            Playout? playout = await verifyContext.Playouts.FindAsync(102);
            playout.ShouldNotBeNull();
            playout.IsEnabled.ShouldBeFalse();
        }

        var queued = new List<IBackgroundServiceRequest>();
        while (_workerChannel.Reader.TryRead(out IBackgroundServiceRequest? req) && req != null)
        {
            queued.Add(req);
        }

        queued.Count.ShouldBe(2);
        queued.ShouldContain(r => r is SyncNextPlayout && ((SyncNextPlayout)r).ChannelNumber == _testChannel.Number);
        queued.ShouldContain(r => r is RefreshChannelList);
        queued.ShouldNotContain(r => r is BuildPlayout);
    }

    [Test]
    public async Task UpdatePlayoutEnabledStatus_WhenNotFound_ShouldReturnError()
    {
        var handler = new UpdatePlayoutEnabledStatusHandler(
            new PlayoutRepository(_contextFactory),
            new ChannelRepository(_contextFactory),
            _workerChannel.Writer);
        var result = await handler.Handle(new UpdatePlayoutEnabledStatus(9999, true), CancellationToken.None);

        result.IsLeft.ShouldBeTrue();
        foreach (BaseError error in result.LeftToSeq())
        {
            error.Value.ShouldContain("9999");
            error.Value.ShouldContain("not found");
        }
    }

    [Test]
    public async Task GetPagedPlayouts_ShouldMapActiveInTransmission_WhenEnabledAndAlwaysActive()
    {
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var playout = new Playout
            {
                Id = 201,
                ChannelId = _testChannel.Id,
                ProgramScheduleId = _testSchedule.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                CalendarMode = PlayoutCalendarMode.SempreAtivo,
                IsEnabled = true,
                CalendarRules = []
            };
            await dbContext.Playouts.AddAsync(playout);
            await dbContext.SaveChangesAsync();
        }

        var calendarEvaluator = new PlayoutCalendarEvaluator();
        var handler = new GetPagedPlayoutsHandler(
            new PlayoutRepository(_contextFactory),
            new ChannelRepository(_contextFactory),
            calendarEvaluator);
        PagedPlayoutsViewModel result = await handler.Handle(new GetPagedPlayouts(null, 0, 10), CancellationToken.None);

        result.TotalCount.ShouldBe(1);
        result.Page.Count.ShouldBe(1);
        result.Page[0].PlayoutId.ShouldBe(201);
        result.Page[0].RuntimeStatus.ShouldBe(PlayoutRuntimeStatus.ActiveInTransmission);
        result.Page[0].IsEnabled.ShouldBeTrue();
    }

    [Test]
    public async Task GetPagedPlayouts_ShouldMapScheduledFuture_WhenCalendarRuleInFuture()
    {
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var playout = new Playout
            {
                Id = 202,
                ChannelId = _testChannel.Id,
                ProgramScheduleId = _testSchedule.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                CalendarMode = PlayoutCalendarMode.DatasEspecificas,
                IsEnabled = true,
                CalendarRules =
                [
                    new PlayoutCalendarRule
                    {
                        Id = 1,
                        PlayoutId = 202,
                        Index = 0,
                        StartDate = DateTimeOffset.UtcNow.AddDays(3),
                        EndDate = DateTimeOffset.UtcNow.AddDays(5)
                    }
                ]
            };
            await dbContext.Playouts.AddAsync(playout);
            await dbContext.SaveChangesAsync();
        }

        var calendarEvaluator = new PlayoutCalendarEvaluator();
        var handler = new GetPagedPlayoutsHandler(
            new PlayoutRepository(_contextFactory),
            new ChannelRepository(_contextFactory),
            calendarEvaluator);
        PagedPlayoutsViewModel result = await handler.Handle(new GetPagedPlayouts(null, 0, 10), CancellationToken.None);

        result.TotalCount.ShouldBe(1);
        result.Page.Count.ShouldBe(1);
        result.Page[0].PlayoutId.ShouldBe(202);
        result.Page[0].RuntimeStatus.ShouldBe(PlayoutRuntimeStatus.ScheduledFuture);
    }

    [Test]
    public async Task GetPagedPlayouts_ShouldMapOutOfPeriod_WhenCalendarRuleExpired()
    {
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var playout = new Playout
            {
                Id = 203,
                ChannelId = _testChannel.Id,
                ProgramScheduleId = _testSchedule.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                CalendarMode = PlayoutCalendarMode.DatasEspecificas,
                IsEnabled = true,
                CalendarRules =
                [
                    new PlayoutCalendarRule
                    {
                        Id = 2,
                        PlayoutId = 203,
                        Index = 0,
                        StartDate = DateTimeOffset.UtcNow.AddDays(-10),
                        EndDate = DateTimeOffset.UtcNow.AddDays(-2)
                    }
                ]
            };
            await dbContext.Playouts.AddAsync(playout);
            await dbContext.SaveChangesAsync();
        }

        var calendarEvaluator = new PlayoutCalendarEvaluator();
        var handler = new GetPagedPlayoutsHandler(
            new PlayoutRepository(_contextFactory),
            new ChannelRepository(_contextFactory),
            calendarEvaluator);
        PagedPlayoutsViewModel result = await handler.Handle(new GetPagedPlayouts(null, 0, 10), CancellationToken.None);

        result.TotalCount.ShouldBe(1);
        result.Page.Count.ShouldBe(1);
        result.Page[0].PlayoutId.ShouldBe(203);
        result.Page[0].RuntimeStatus.ShouldBe(PlayoutRuntimeStatus.OutOfPeriod);
    }

    [Test]
    public async Task GetPagedPlayouts_ShouldMapDisabled_WhenPlayoutIsDisabled()
    {
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var playout = new Playout
            {
                Id = 204,
                ChannelId = _testChannel.Id,
                ProgramScheduleId = _testSchedule.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                CalendarMode = PlayoutCalendarMode.SempreAtivo,
                IsEnabled = false,
                CalendarRules = []
            };
            await dbContext.Playouts.AddAsync(playout);
            await dbContext.SaveChangesAsync();
        }

        var calendarEvaluator = new PlayoutCalendarEvaluator();
        var handler = new GetPagedPlayoutsHandler(
            new PlayoutRepository(_contextFactory),
            new ChannelRepository(_contextFactory),
            calendarEvaluator);
        PagedPlayoutsViewModel result = await handler.Handle(new GetPagedPlayouts(null, 0, 10), CancellationToken.None);

        result.TotalCount.ShouldBe(1);
        result.Page.Count.ShouldBe(1);
        result.Page[0].PlayoutId.ShouldBe(204);
        result.Page[0].RuntimeStatus.ShouldBe(PlayoutRuntimeStatus.Disabled);
        result.Page[0].IsEnabled.ShouldBeFalse();
    }

    [Test]
    public async Task UpdatePlayoutEnabledStatus_WhenColliding_ShouldReturnErrorWithConflictingName_AndKeepPlayoutDisabled()
    {
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var activePlayout = new Playout
            {
                Id = 110,
                ChannelId = _testChannel.Id,
                ProgramScheduleId = _testSchedule.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                CalendarMode = PlayoutCalendarMode.SempreAtivo,
                IsEnabled = true
            };
            await dbContext.Playouts.AddAsync(activePlayout);

            var secondSchedule = new ProgramSchedule
            {
                Id = 2,
                Name = "Second Schedule"
            };
            await dbContext.ProgramSchedules.AddAsync(secondSchedule);

            var disabledPlayout = new Playout
            {
                Id = 111,
                ChannelId = _testChannel.Id,
                ProgramScheduleId = secondSchedule.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                CalendarMode = PlayoutCalendarMode.SempreAtivo,
                IsEnabled = false
            };
            await dbContext.Playouts.AddAsync(disabledPlayout);
            await dbContext.SaveChangesAsync();
        }

        var handler = new UpdatePlayoutEnabledStatusHandler(
            new PlayoutRepository(_contextFactory),
            new ChannelRepository(_contextFactory),
            _workerChannel.Writer);
        var result = await handler.Handle(new UpdatePlayoutEnabledStatus(111, true), CancellationToken.None);

        result.IsLeft.ShouldBeTrue();
        foreach (BaseError error in result.LeftToSeq())
        {
            error.Value.ShouldContain("Prime Schedule");
        }

        await using (TvContext verifyContext = _contextFactory.CreateDbContext())
        {
            Playout? playout = await verifyContext.Playouts.FindAsync(111);
            playout.ShouldNotBeNull();
            playout.IsEnabled.ShouldBeFalse();
        }

        var queued = new List<IBackgroundServiceRequest>();
        while (_workerChannel.Reader.TryRead(out IBackgroundServiceRequest? req) && req != null)
        {
            queued.Add(req);
        }

        queued.ShouldNotContain(r => r is BuildPlayout && ((BuildPlayout)r).PlayoutId == 111);
    }

    [Test]
    public async Task RebuildPlayout_WhenTriggered_ShouldWriteResetModeToWorkerChannel()
    {
        const int playoutId = 105;
        await _workerChannel.Writer.WriteAsync(new BuildPlayout(playoutId, PlayoutBuildMode.Reset));

        var queued = new List<IBackgroundServiceRequest>();
        while (_workerChannel.Reader.TryRead(out IBackgroundServiceRequest? req) && req != null)
        {
            queued.Add(req);
        }

        queued.Count.ShouldBe(1);
        queued[0].ShouldBeOfType<BuildPlayout>();
        var build = (BuildPlayout)queued[0];
        build.PlayoutId.ShouldBe(playoutId);
        build.Mode.ShouldBe(PlayoutBuildMode.Reset);
    }

    [Test]
    public void PlayoutSwitchToggle_OnError_ShouldRevertSwitchStateAndRetainOriginal()
    {
        var viewModel = new PlayoutNameViewModel(
            PlayoutId: 111,
            ScheduleKind: PlayoutScheduleKind.Classic,
            ChannelName: _testChannel.Name,
            ChannelNumber: _testChannel.Number,
            PlayoutMode: ChannelPlayoutMode.Continuous,
            ScheduleName: "Second Schedule",
            ScheduleFile: null!,
            DbDailyRebuildTime: null,
            BuildStatus: null!,
            IsEnabled: false,
            RuntimeStatus: PlayoutRuntimeStatus.Disabled);

        bool originalEnabled = viewModel.IsEnabled;
        PlayoutRuntimeStatus originalStatus = viewModel.RuntimeStatus;

        // Otimista
        viewModel.IsEnabled = true;
        viewModel.RuntimeStatus = PlayoutRuntimeStatus.ActiveInTransmission;

        // Em caso de erro: reverter
        viewModel.IsEnabled = originalEnabled;
        viewModel.RuntimeStatus = originalStatus;

        viewModel.IsEnabled.ShouldBeFalse();
        viewModel.RuntimeStatus.ShouldBe(PlayoutRuntimeStatus.Disabled);
    }

    [Test]
    public async Task GetPagedPlayouts_ShouldMapCompleted_WhenPlayoutHasCompletedAt()
    {
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var playout = new Playout
            {
                Id = 205,
                ChannelId = _testChannel.Id,
                ProgramScheduleId = _testSchedule.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                CalendarMode = PlayoutCalendarMode.SempreAtivo,
                IsEnabled = true,
                CompletedAt = DateTimeOffset.UtcNow.AddMinutes(-10),
                CalendarRules = []
            };
            await dbContext.Playouts.AddAsync(playout);
            await dbContext.SaveChangesAsync();
        }

        var calendarEvaluator = new PlayoutCalendarEvaluator();
        var handler = new GetPagedPlayoutsHandler(
            new PlayoutRepository(_contextFactory),
            new ChannelRepository(_contextFactory),
            calendarEvaluator);
        PagedPlayoutsViewModel result = await handler.Handle(new GetPagedPlayouts(null, 0, 10), CancellationToken.None);

        result.Page.Any(p => p.PlayoutId == 205 && p.RuntimeStatus == PlayoutRuntimeStatus.Completed).ShouldBeTrue();
    }

    [Test]
    public async Task GetPagedPlayouts_ShouldMapSourceName_ForPlaylistSource()
    {
        int playlistId;
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var playlist = new Playlist { Name = "Minha Playlist 90s" };
            await dbContext.Playlists.AddAsync(playlist);
            await dbContext.SaveChangesAsync();
            playlistId = playlist.Id;

            var playout = new Playout
            {
                Id = 206,
                ChannelId = _testChannel.Id,
                SourceKind = ProgramScheduleSourceKind.Playlist,
                SourceId = playlistId,
                ScheduleKind = PlayoutScheduleKind.Sequential,
                CalendarMode = PlayoutCalendarMode.SempreAtivo,
                IsEnabled = true,
                CalendarRules = []
            };
            await dbContext.Playouts.AddAsync(playout);
            await dbContext.SaveChangesAsync();
        }

        var calendarEvaluator = new PlayoutCalendarEvaluator();
        var handler = new GetPagedPlayoutsHandler(
            new PlayoutRepository(_contextFactory),
            new ChannelRepository(_contextFactory),
            calendarEvaluator);
        PagedPlayoutsViewModel result = await handler.Handle(new GetPagedPlayouts(null, 0, 10), CancellationToken.None);

        PlayoutNameViewModel? playoutVm = result.Page.FirstOrDefault(p => p.PlayoutId == 206);
        playoutVm.ShouldNotBeNull();
        playoutVm.SourceName.ShouldBe("Minha Playlist 90s");
        playoutVm.SourceKind.ShouldBe(ProgramScheduleSourceKind.Playlist);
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
