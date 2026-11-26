using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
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
using LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Shouldly;
using Channel = ErsatzTV.Core.Domain.Channel;

namespace ErsatzTV.Tests.Playouts;

[TestFixture]
public class UniversalPlayoutCollisionHandlerTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private Channel<IBackgroundServiceRequest> _workerChannel;

    private Channel _testChannel;
    private ProgramSchedule _primeSchedule;
    private ProgramSchedule _secondSchedule;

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
            Name = "Test Channel",
            FFmpegProfileId = 1,
            PlayoutMode = ChannelPlayoutMode.Continuous,
            Mode = ChannelMode.Television
        };
        await dbContext.Channels.AddAsync(_testChannel);

        _primeSchedule = new ProgramSchedule
        {
            Id = 10,
            Name = "Prime Schedule"
        };
        await dbContext.ProgramSchedules.AddAsync(_primeSchedule);

        _secondSchedule = new ProgramSchedule
        {
            Id = 20,
            Name = "Second Schedule"
        };
        await dbContext.ProgramSchedules.AddAsync(_secondSchedule);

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
    public async Task CreateUniversalPlayout_WhenColliding_ShouldReturnErrorWithConflictingName_AndNotPersist()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        // Playout existente 24/7 ativo com schedule "Prime Schedule"
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var existing = new Playout
            {
                Id = 101,
                ChannelId = _testChannel.Id,
                ProgramScheduleId = _primeSchedule.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                CalendarMode = PlayoutCalendarMode.SempreAtivo,
                IsEnabled = true
            };
            await dbContext.Playouts.AddAsync(existing, cts.Token);
            await dbContext.SaveChangesAsync(cts.Token);
        }

        var handler = new CreateUniversalPlayoutHandler(
            _workerChannel.Writer,
            new ErsatzTV.Infrastructure.Data.Repositories.PlayoutRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ChannelRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ProgramScheduleRepository(_contextFactory));

        var command = new CreateUniversalPlayout(
            _testChannel.Id,
            ProgramScheduleSourceKind.Schedule,
            _secondSchedule.Id,
            ScheduleFile: null,
            DeliveryMode: PlayoutDeliveryMode.Loop,
            PlaybackOrder: PlayoutPlaybackOrder.Sequencial,
            WindowEndBehavior: PlayoutWindowEndBehavior.TerminarItemAtual,
            FolderLibraryId: null,
            Folder: null,
            DailyStartTime: null,
            DailyEndTime: null,
            CompletedAt: null,
            DaysToBuild: 2,
            ScreenLayoutId: null,
            CalendarMode: PlayoutCalendarMode.SempreAtivo,
            CalendarRules: new List<PlayoutCalendarRuleDto>(),
            IsEnabled: true);

        Either<BaseError, CreatePlayoutResponse> result = await handler.Handle(command, cts.Token);

        result.IsLeft.ShouldBeTrue();
        string error = result.LeftToSeq().Head().Value;
        error.ShouldContain("Prime Schedule");

        // Confirma que não persistiu o novo playout
        await using (TvContext verifyContext = _contextFactory.CreateDbContext())
        {
            int count = await verifyContext.Playouts.CountAsync(cts.Token);
            count.ShouldBe(1);
        }
    }

    [Test]
    public async Task CreateUniversalPlayout_WhenDisabled_ShouldSucceedEvenIfOverlapping()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var existing = new Playout
            {
                Id = 101,
                ChannelId = _testChannel.Id,
                ProgramScheduleId = _primeSchedule.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                CalendarMode = PlayoutCalendarMode.SempreAtivo,
                IsEnabled = true
            };
            await dbContext.Playouts.AddAsync(existing, cts.Token);
            await dbContext.SaveChangesAsync(cts.Token);
        }

        var handler = new CreateUniversalPlayoutHandler(
            _workerChannel.Writer,
            new ErsatzTV.Infrastructure.Data.Repositories.PlayoutRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ChannelRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ProgramScheduleRepository(_contextFactory));

        var command = new CreateUniversalPlayout(
            _testChannel.Id,
            ProgramScheduleSourceKind.Schedule,
            _secondSchedule.Id,
            ScheduleFile: null,
            DeliveryMode: PlayoutDeliveryMode.Loop,
            PlaybackOrder: PlayoutPlaybackOrder.Sequencial,
            WindowEndBehavior: PlayoutWindowEndBehavior.TerminarItemAtual,
            FolderLibraryId: null,
            Folder: null,
            DailyStartTime: null,
            DailyEndTime: null,
            CompletedAt: null,
            DaysToBuild: 2,
            ScreenLayoutId: null,
            CalendarMode: PlayoutCalendarMode.SempreAtivo,
            CalendarRules: new List<PlayoutCalendarRuleDto>(),
            IsEnabled: false);

        Either<BaseError, CreatePlayoutResponse> result = await handler.Handle(command, cts.Token);

        result.IsRight.ShouldBeTrue();

        await using (TvContext verifyContext = _contextFactory.CreateDbContext())
        {
            int count = await verifyContext.Playouts.CountAsync(cts.Token);
            count.ShouldBe(2);
        }
    }

    [Test]
    public async Task UpdateUniversalPlayout_WhenColliding_ShouldReturnErrorWithConflictingName_AndNotPersist()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var p1 = new Playout
            {
                Id = 101,
                ChannelId = _testChannel.Id,
                ProgramScheduleId = _primeSchedule.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                CalendarMode = PlayoutCalendarMode.SempreAtivo,
                IsEnabled = true
            };
            var p2 = new Playout
            {
                Id = 102,
                ChannelId = _testChannel.Id,
                ProgramScheduleId = _secondSchedule.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                CalendarMode = PlayoutCalendarMode.SempreAtivo,
                IsEnabled = false
            };
            await dbContext.Playouts.AddRangeAsync(new[] { p1, p2 }, cts.Token);
            await dbContext.SaveChangesAsync(cts.Token);
        }

        var handler = new UpdateUniversalPlayoutHandler(
            _workerChannel.Writer,
            new ErsatzTV.Infrastructure.Data.Repositories.PlayoutRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ChannelRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ProgramScheduleRepository(_contextFactory));

        // Tenta editar p2 ativando-o (IsEnabled = true) em 24/7
        var command = new UpdateUniversalPlayout(
            102,
            ProgramScheduleSourceKind.Schedule,
            _secondSchedule.Id,
            ScheduleFile: null,
            DeliveryMode: PlayoutDeliveryMode.Loop,
            PlaybackOrder: PlayoutPlaybackOrder.Sequencial,
            WindowEndBehavior: PlayoutWindowEndBehavior.TerminarItemAtual,
            FolderLibraryId: null,
            Folder: null,
            DailyStartTime: null,
            DailyEndTime: null,
            CompletedAt: null,
            DaysToBuild: 2,
            ScreenLayoutId: null,
            CalendarMode: PlayoutCalendarMode.SempreAtivo,
            CalendarRules: new List<PlayoutCalendarRuleDto>(),
            IsEnabled: true);

        Either<BaseError, Unit> result = await handler.Handle(command, cts.Token);

        result.IsLeft.ShouldBeTrue();
        string error = result.LeftToSeq().Head().Value;
        error.ShouldContain("Prime Schedule");

        // Confirma que p2 não foi alterado para ativado
        await using (TvContext verifyContext = _contextFactory.CreateDbContext())
        {
            Playout? p2InDb = await verifyContext.Playouts.FindAsync(new object[] { 102 }, cts.Token);
            p2InDb.ShouldNotBeNull();
            p2InDb.IsEnabled.ShouldBeFalse();
        }
    }

    [Test]
    public async Task UpdatePlayoutEnabledStatus_WhenColliding_ShouldReturnErrorWithConflictingName_AndNotEnable()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var p1 = new Playout
            {
                Id = 101,
                ChannelId = _testChannel.Id,
                ProgramScheduleId = _primeSchedule.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                CalendarMode = PlayoutCalendarMode.SempreAtivo,
                IsEnabled = true
            };
            var p2 = new Playout
            {
                Id = 102,
                ChannelId = _testChannel.Id,
                ProgramScheduleId = _secondSchedule.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                CalendarMode = PlayoutCalendarMode.SempreAtivo,
                IsEnabled = false
            };
            await dbContext.Playouts.AddRangeAsync(new[] { p1, p2 }, cts.Token);
            await dbContext.SaveChangesAsync(cts.Token);
        }

        var handler = new UpdatePlayoutEnabledStatusHandler(
            new ErsatzTV.Infrastructure.Data.Repositories.PlayoutRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ChannelRepository(_contextFactory),
            _workerChannel.Writer);

        Either<BaseError, Unit> result = await handler.Handle(new UpdatePlayoutEnabledStatus(102, true), cts.Token);

        result.IsLeft.ShouldBeTrue();
        string error = result.LeftToSeq().Head().Value;
        error.ShouldContain("Prime Schedule");

        // Confirma que p2 continua desativado
        await using (TvContext verifyContext = _contextFactory.CreateDbContext())
        {
            Playout? p2InDb = await verifyContext.Playouts.FindAsync(new object[] { 102 }, cts.Token);
            p2InDb.ShouldNotBeNull();
            p2InDb.IsEnabled.ShouldBeFalse();
        }

        // Nenhuma requisição de rebuild deve ter sido enfileirada
        var queued = new List<IBackgroundServiceRequest>();
        while (_workerChannel.Reader.TryRead(out IBackgroundServiceRequest? req) && req != null)
        {
            queued.Add(req);
        }
        queued.ShouldBeEmpty();
    }

    [Test]
    public async Task TogglePlayoutEnabled_WhenColliding_ShouldReturnErrorWithConflictingName()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var p1 = new Playout
            {
                Id = 101,
                ChannelId = _testChannel.Id,
                ProgramScheduleId = _primeSchedule.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                CalendarMode = PlayoutCalendarMode.SempreAtivo,
                IsEnabled = true
            };
            var p2 = new Playout
            {
                Id = 102,
                ChannelId = _testChannel.Id,
                ProgramScheduleId = _secondSchedule.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                CalendarMode = PlayoutCalendarMode.SempreAtivo,
                IsEnabled = false
            };
            await dbContext.Playouts.AddRangeAsync(new[] { p1, p2 }, cts.Token);
            await dbContext.SaveChangesAsync(cts.Token);
        }

        var handler = new UpdatePlayoutEnabledStatusHandler(
            new ErsatzTV.Infrastructure.Data.Repositories.PlayoutRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ChannelRepository(_contextFactory),
            _workerChannel.Writer);

        Either<BaseError, Unit> result = await handler.Handle(new TogglePlayoutEnabled(102, true), cts.Token);

        result.IsLeft.ShouldBeTrue();
        string error = result.LeftToSeq().Head().Value;
        error.ShouldContain("Prime Schedule");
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
