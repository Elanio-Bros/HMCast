using System;
using System.Collections.Generic;
using System.Data.Common;
using System.IO.Abstractions;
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
using MediatR;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NUnit.Framework;
using Shouldly;
using Channel = ErsatzTV.Core.Domain.Channel;

namespace ErsatzTV.Tests.Playouts;

[TestFixture]
public class UniversalPlayoutSiblingRebuildTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private Channel<IBackgroundServiceRequest> _workerChannel;
    private IFileSystem _fileSystem;
    private IMediator _mediator;

    private Channel _testChannel;
    private ProgramSchedule _scheduleA;
    private ProgramSchedule _scheduleB;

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
        _fileSystem = Substitute.For<IFileSystem>();
        _mediator = Substitute.For<IMediator>();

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

        _scheduleA = new ProgramSchedule { Id = 10, Name = "Schedule A" };
        _scheduleB = new ProgramSchedule { Id = 20, Name = "Schedule B" };
        await dbContext.ProgramSchedules.AddRangeAsync(_scheduleA, _scheduleB);

        await dbContext.SaveChangesAsync();
    }

    [TearDown]
    public async Task TearDown()
    {
        await _connection.DisposeAsync();
    }

    [Test]
    public async Task CreateUniversalPlayout_Should_Rebuild_Existing_Sibling_Playout_On_Same_Channel()
    {
        // Playout existente (irmão) no mesmo canal: Seg a Sex
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var sibling = new Playout
            {
                Id = 10,
                ChannelId = _testChannel.Id,
                ProgramScheduleId = _scheduleA.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                SourceKind = ProgramScheduleSourceKind.Schedule,
                SourceId = _scheduleA.Id,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                CalendarMode = PlayoutCalendarMode.DiasDaSemana,
                CalendarRules =
                [
                    new PlayoutCalendarRule
                    {
                        Index = 0,
                        DaysOfWeek = CalendarDayOfWeek.Monday | CalendarDayOfWeek.Tuesday | CalendarDayOfWeek.Wednesday |
                                     CalendarDayOfWeek.Thursday | CalendarDayOfWeek.Friday
                    }
                ],
                IsEnabled = true
            };

            await dbContext.Playouts.AddAsync(sibling);
            await dbContext.SaveChangesAsync();
        }

        // Limpar mensagens do canal
        while (_workerChannel.Reader.TryRead(out _)) { }

        // Criar novo playout no mesmo canal: Sáb e Dom (sem colisão)
        var handler = new CreateUniversalPlayoutHandler(
            _workerChannel.Writer,
            new ErsatzTV.Infrastructure.Data.Repositories.PlayoutRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ChannelRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ProgramScheduleRepository(_contextFactory));
        var command = new CreateUniversalPlayout(
            _testChannel.Id,
            ProgramScheduleSourceKind.Schedule,
            _scheduleB.Id,
            null,
            PlayoutDeliveryMode.Loop,
            2,
            null,
            PlayoutCalendarMode.DiasDaSemana,
            [
                new PlayoutCalendarRuleDto
                {
                    Index = 0,
                    DaysOfWeek = CalendarDayOfWeek.Saturday | CalendarDayOfWeek.Sunday
                }
            ],
            IsEnabled: true,
            PlaybackOrder: PlayoutPlaybackOrder.Sequencial,
            WindowEndBehavior: PlayoutWindowEndBehavior.TerminarItemAtual);

        var result = await handler.Handle(command, CancellationToken.None);
        result.IsRight.ShouldBeTrue();

        var messages = new List<IBackgroundServiceRequest>();
        while (_workerChannel.Reader.TryRead(out IBackgroundServiceRequest? req))
        {
            if (req != null)
            {
                messages.Add(req);
            }
        }

        // Deve conter BuildPlayout(10, PlayoutBuildMode.Reset) para reconstruir o irmão
        messages.OfType<BuildPlayout>().Any(bp => bp.PlayoutId == 10 && bp.Mode == PlayoutBuildMode.Reset).ShouldBeTrue();
    }

    [Test]
    public async Task UpdateUniversalPlayout_Should_Rebuild_Sibling_Playout_On_Same_Channel()
    {
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var sibling = new Playout
            {
                Id = 10,
                ChannelId = _testChannel.Id,
                ProgramScheduleId = _scheduleA.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                SourceKind = ProgramScheduleSourceKind.Schedule,
                SourceId = _scheduleA.Id,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                CalendarMode = PlayoutCalendarMode.DiasDaSemana,
                CalendarRules =
                [
                    new PlayoutCalendarRule
                    {
                        Index = 0,
                        DaysOfWeek = CalendarDayOfWeek.Monday | CalendarDayOfWeek.Tuesday | CalendarDayOfWeek.Wednesday
                    }
                ],
                IsEnabled = true
            };

            var target = new Playout
            {
                Id = 20,
                ChannelId = _testChannel.Id,
                ProgramScheduleId = _scheduleB.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                SourceKind = ProgramScheduleSourceKind.Schedule,
                SourceId = _scheduleB.Id,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                CalendarMode = PlayoutCalendarMode.DiasDaSemana,
                CalendarRules =
                [
                    new PlayoutCalendarRule
                    {
                        Index = 0,
                        DaysOfWeek = CalendarDayOfWeek.Thursday | CalendarDayOfWeek.Friday
                    }
                ],
                IsEnabled = true
            };

            await dbContext.Playouts.AddRangeAsync(sibling, target);
            await dbContext.SaveChangesAsync();
        }

        while (_workerChannel.Reader.TryRead(out _)) { }

        var handler = new UpdateUniversalPlayoutHandler(
            _workerChannel.Writer,
            new ErsatzTV.Infrastructure.Data.Repositories.PlayoutRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ChannelRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ProgramScheduleRepository(_contextFactory));
        var command = new UpdateUniversalPlayout(
            20,
            ProgramScheduleSourceKind.Schedule,
            _scheduleB.Id,
            null,
            PlayoutDeliveryMode.Loop,
            2,
            null,
            PlayoutCalendarMode.DiasDaSemana,
            [
                new PlayoutCalendarRuleDto
                {
                    Index = 0,
                    DaysOfWeek = CalendarDayOfWeek.Saturday | CalendarDayOfWeek.Sunday
                }
            ],
            IsEnabled: true,
            PlaybackOrder: PlayoutPlaybackOrder.Sequencial,
            WindowEndBehavior: PlayoutWindowEndBehavior.TerminarItemAtual);

        var result = await handler.Handle(command, CancellationToken.None);
        result.IsRight.ShouldBeTrue();

        var messages = new List<IBackgroundServiceRequest>();
        while (_workerChannel.Reader.TryRead(out IBackgroundServiceRequest? req))
        {
            if (req != null)
            {
                messages.Add(req);
            }
        }

        // Deve conter BuildPlayout(10, PlayoutBuildMode.Reset) para reconstruir o irmão
        messages.OfType<BuildPlayout>().Any(bp => bp.PlayoutId == 10 && bp.Mode == PlayoutBuildMode.Reset).ShouldBeTrue();
    }

    [Test]
    public async Task UpdatePlayoutEnabledStatus_Should_Rebuild_Sibling_Playout_On_Same_Channel()
    {
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var sibling = new Playout
            {
                Id = 10,
                ChannelId = _testChannel.Id,
                ProgramScheduleId = _scheduleA.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                SourceKind = ProgramScheduleSourceKind.Schedule,
                SourceId = _scheduleA.Id,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                CalendarMode = PlayoutCalendarMode.DiasDaSemana,
                CalendarRules =
                [
                    new PlayoutCalendarRule
                    {
                        Index = 0,
                        DaysOfWeek = CalendarDayOfWeek.Monday | CalendarDayOfWeek.Tuesday
                    }
                ],
                IsEnabled = true
            };

            var target = new Playout
            {
                Id = 20,
                ChannelId = _testChannel.Id,
                ProgramScheduleId = _scheduleB.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                SourceKind = ProgramScheduleSourceKind.Schedule,
                SourceId = _scheduleB.Id,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                CalendarMode = PlayoutCalendarMode.DiasDaSemana,
                CalendarRules =
                [
                    new PlayoutCalendarRule
                    {
                        Index = 0,
                        DaysOfWeek = CalendarDayOfWeek.Thursday | CalendarDayOfWeek.Friday
                    }
                ],
                IsEnabled = true
            };

            await dbContext.Playouts.AddRangeAsync(sibling, target);
            await dbContext.SaveChangesAsync();
        }

        while (_workerChannel.Reader.TryRead(out _)) { }

        var handler = new UpdatePlayoutEnabledStatusHandler(
            new ErsatzTV.Infrastructure.Data.Repositories.PlayoutRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ChannelRepository(_contextFactory),
            _workerChannel.Writer);
        var command = new UpdatePlayoutEnabledStatus(20, false);

        var result = await handler.Handle(command, CancellationToken.None);
        result.IsRight.ShouldBeTrue();

        var messages = new List<IBackgroundServiceRequest>();
        while (_workerChannel.Reader.TryRead(out IBackgroundServiceRequest? req))
        {
            if (req != null)
            {
                messages.Add(req);
            }
        }

        // Deve conter BuildPlayout(10, PlayoutBuildMode.Refresh) para reconstruir o irmão sem corte (T12.16)
        messages.OfType<BuildPlayout>().Any(bp => bp.PlayoutId == 10 && bp.Mode == PlayoutBuildMode.Refresh).ShouldBeTrue();
    }

    [Test]
    public async Task DeletePlayout_Should_Rebuild_Sibling_Playout_On_Same_Channel()
    {
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var sibling = new Playout
            {
                Id = 10,
                ChannelId = _testChannel.Id,
                ProgramScheduleId = _scheduleA.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                SourceKind = ProgramScheduleSourceKind.Schedule,
                SourceId = _scheduleA.Id,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                CalendarMode = PlayoutCalendarMode.DiasDaSemana,
                CalendarRules =
                [
                    new PlayoutCalendarRule
                    {
                        Index = 0,
                        DaysOfWeek = CalendarDayOfWeek.Monday | CalendarDayOfWeek.Tuesday
                    }
                ],
                IsEnabled = true
            };

            var target = new Playout
            {
                Id = 20,
                ChannelId = _testChannel.Id,
                ProgramScheduleId = _scheduleB.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                SourceKind = ProgramScheduleSourceKind.Schedule,
                SourceId = _scheduleB.Id,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                CalendarMode = PlayoutCalendarMode.DiasDaSemana,
                CalendarRules =
                [
                    new PlayoutCalendarRule
                    {
                        Index = 0,
                        DaysOfWeek = CalendarDayOfWeek.Thursday | CalendarDayOfWeek.Friday
                    }
                ],
                IsEnabled = true
            };

            await dbContext.Playouts.AddRangeAsync(sibling, target);
            await dbContext.SaveChangesAsync();
        }

        while (_workerChannel.Reader.TryRead(out _)) { }

        var handler = new DeletePlayoutHandler(
            _workerChannel.Writer,
            new ErsatzTV.Infrastructure.Data.Repositories.PlayoutRepository(_contextFactory),
            _fileSystem,
            _mediator);
        var command = new DeletePlayout(20);

        var result = await handler.Handle(command, CancellationToken.None);
        result.IsRight.ShouldBeTrue();

        var messages = new List<IBackgroundServiceRequest>();
        while (_workerChannel.Reader.TryRead(out IBackgroundServiceRequest? req))
        {
            if (req != null)
            {
                messages.Add(req);
            }
        }

        // Deve conter BuildPlayout(10, PlayoutBuildMode.Reset) para reconstruir o irmão
        messages.OfType<BuildPlayout>().Any(bp => bp.PlayoutId == 10 && bp.Mode == PlayoutBuildMode.Reset).ShouldBeTrue();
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
