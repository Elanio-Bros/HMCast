using System;
using System.Collections.Generic;
using System.Data.Common;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using System.Xml.Linq;
using ErsatzTV.Application;
using ErsatzTV.Application.Channels;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Filler;
using ErsatzTV.Infrastructure.Data.Repositories;
using ErsatzTV.Core.Domain.Scheduling;
using ErsatzTV.Core.Scheduling;
using ErsatzTV.Infrastructure;
using ErsatzTV.Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Shouldly;
using Channel = ErsatzTV.Core.Domain.Channel;

namespace ErsatzTV.Tests.Playouts;

[TestFixture]
public class ChangeChannelOnEditTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private Channel<IBackgroundServiceRequest> _workerChannel;

    private Channel _channelA;
    private Channel _channelB;
    private ProgramSchedule _scheduleA;
    private ProgramSchedule _scheduleB;
    private Movie _movie;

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
            Name = "Test Profile",
            ResolutionId = 1,
            ThreadCount = 0
        };
        await dbContext.FFmpegProfiles.AddAsync(ffmpegProfile);

        _channelA = new Channel(Guid.NewGuid())
        {
            Id = 1,
            Number = "1.1",
            Name = "Channel A",
            FFmpegProfileId = 1,
            PlayoutMode = ChannelPlayoutMode.Continuous,
            Mode = ChannelMode.Television
        };

        _channelB = new Channel(Guid.NewGuid())
        {
            Id = 2,
            Number = "2.1",
            Name = "Channel B",
            FFmpegProfileId = 1,
            PlayoutMode = ChannelPlayoutMode.Continuous,
            Mode = ChannelMode.Television
        };
        await dbContext.Channels.AddRangeAsync(_channelA, _channelB);

        _scheduleA = new ProgramSchedule { Id = 10, Name = "Schedule A" };
        _scheduleB = new ProgramSchedule { Id = 20, Name = "Schedule B" };
        await dbContext.ProgramSchedules.AddRangeAsync(_scheduleA, _scheduleB);

        var mediaSource = new LocalMediaSource { Id = 1 };
        await dbContext.LocalMediaSources.AddAsync(mediaSource);

        var testLibrary = new LocalLibrary
        {
            Id = 10,
            Name = "Test Library",
            MediaKind = LibraryMediaKind.Movies,
            MediaSourceId = 1,
            Paths = new List<LibraryPath> { new() { Id = 1, Path = "/media/movies" } }
        };
        await dbContext.LocalLibraries.AddAsync(testLibrary);

        _movie = new Movie
        {
            Id = 101,
            LibraryPathId = 1,
            MovieMetadata = [new MovieMetadata { Title = "Movie 1", ReleaseDate = new DateTime(2020, 1, 1) }],
            MediaVersions = [new MediaVersion { Duration = TimeSpan.FromHours(1), MediaFiles = [new MediaFile { Path = "/movies/1.mkv", PathHash = "hash-1" }] }]
        };
        await dbContext.Movies.AddAsync(_movie);

        await dbContext.SaveChangesAsync();
    }

    [TearDown]
    public async Task TearDown()
    {
        await _connection.DisposeAsync();
    }

    [Test]
    public async Task ChangeChannel_WithoutConflict_Should_UpdateChannel_ClearAnchorsHistoryItems_And_RebuildSiblingsOnBothChannels()
    {
        // Channel A: irmão ativo (Id 10, Segunda a Quarta) e target (Id 20, Quinta a Sexta)
        // Channel B: irmão ativo (Id 30, Segunda a Quarta)
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var siblingA = new Playout
            {
                Id = 10,
                ChannelId = _channelA.Id,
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

            var siblingB = new Playout
            {
                Id = 30,
                ChannelId = _channelB.Id,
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
                ChannelId = _channelA.Id,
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
                IsEnabled = true,
                Anchor = new PlayoutAnchor { NextStart = DateTime.UtcNow }
            };

            await dbContext.Playouts.AddRangeAsync(siblingA, siblingB, target);
            await dbContext.SaveChangesAsync();

            // Adicionar itens, gaps, âncoras de programa e histórico ao target (Id 20)
            dbContext.PlayoutItems.Add(new PlayoutItem
            {
                PlayoutId = 20,
                MediaItemId = _movie.Id,
                Start = DateTime.UtcNow,
                Finish = DateTime.UtcNow.AddHours(1),
                FillerKind = FillerKind.None
            });

            dbContext.PlayoutGaps.Add(new PlayoutGap
            {
                PlayoutId = 20,
                Start = DateTime.UtcNow.AddHours(1),
                Finish = DateTime.UtcNow.AddHours(1).AddMinutes(5)
            });

            dbContext.PlayoutProgramScheduleItemAnchors.Add(new PlayoutProgramScheduleAnchor
            {
                PlayoutId = 20,
                CollectionType = CollectionType.Collection,
                AnchorDate = DateTime.UtcNow
            });

            dbContext.PlayoutHistory.Add(new PlayoutHistory
            {
                PlayoutId = 20,
                When = DateTime.UtcNow,
                Finish = DateTime.UtcNow.AddHours(1),
                Key = "hist-key"
            });

            await dbContext.SaveChangesAsync();
        }

        // Drenar mensagens pendentes do canal
        while (_workerChannel.Reader.TryRead(out _)) { }

        var handler = new UpdateUniversalPlayoutHandler(
            _workerChannel.Writer,
            new PlayoutRepository(_contextFactory),
            new ChannelRepository(_contextFactory),
            new ProgramScheduleRepository(_contextFactory));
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
                    DaysOfWeek = CalendarDayOfWeek.Thursday | CalendarDayOfWeek.Friday
                }
            ],
            IsEnabled: true,
            PlaybackOrder: PlayoutPlaybackOrder.Sequencial,
            WindowEndBehavior: PlayoutWindowEndBehavior.TerminarItemAtual,
            ChannelId: _channelB.Id);

        var result = await handler.Handle(command, CancellationToken.None);
        result.IsRight.ShouldBeTrue();

        // Verificar banco de dados
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            Playout? updatedPlayout = await dbContext.Playouts
                .Include(p => p.Anchor)
                .FirstOrDefaultAsync(p => p.Id == 20);

            updatedPlayout.ShouldNotBeNull();
            updatedPlayout.ChannelId.ShouldBe(_channelB.Id);
            updatedPlayout.Anchor.ShouldBeNull();

            int itemCount = await dbContext.PlayoutItems.CountAsync(pi => pi.PlayoutId == 20);
            itemCount.ShouldBe(0);

            int gapCount = await dbContext.PlayoutGaps.CountAsync(pg => pg.PlayoutId == 20);
            gapCount.ShouldBe(0);

            int anchorCount = await dbContext.PlayoutProgramScheduleItemAnchors.CountAsync(a => a.PlayoutId == 20);
            anchorCount.ShouldBe(0);

            int historyCount = await dbContext.PlayoutHistory.CountAsync(ph => ph.PlayoutId == 20);
            historyCount.ShouldBe(0);
        }

        // Verificar mensagens de rebuild para ambos os canais
        var messages = new List<IBackgroundServiceRequest>();
        while (_workerChannel.Reader.TryRead(out IBackgroundServiceRequest? req))
        {
            if (req != null)
            {
                messages.Add(req);
            }
        }

        // Playout atualizado recebe Reset
        messages.OfType<BuildPlayout>().Any(bp => bp.PlayoutId == 20 && bp.Mode == PlayoutBuildMode.Reset).ShouldBeTrue();
        // Irmão do canal antigo (Channel A, Id 10) recebe Reset
        messages.OfType<BuildPlayout>().Any(bp => bp.PlayoutId == 10 && bp.Mode == PlayoutBuildMode.Reset).ShouldBeTrue();
        // Irmão do canal novo (Channel B, Id 30) recebe Reset
        messages.OfType<BuildPlayout>().Any(bp => bp.PlayoutId == 30 && bp.Mode == PlayoutBuildMode.Reset).ShouldBeTrue();
        // Disparar RefreshChannelList
        messages.OfType<RefreshChannelList>().Any().ShouldBeTrue();
    }

    [Test]
    public async Task ChangeChannel_WithConflict_Should_BlockWithCollisionError_And_NotModifyDatabase()
    {
        // Channel A: target (Id 20, Sempre Ativo)
        // Channel B: playout colidente existente (Id 30, Sempre Ativo)
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var target = new Playout
            {
                Id = 20,
                ChannelId = _channelA.Id,
                ProgramScheduleId = _scheduleA.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                SourceKind = ProgramScheduleSourceKind.Schedule,
                SourceId = _scheduleA.Id,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                CalendarMode = PlayoutCalendarMode.SempreAtivo,
                IsEnabled = true
            };

            var existingOnB = new Playout
            {
                Id = 30,
                ChannelId = _channelB.Id,
                ProgramScheduleId = _scheduleB.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                SourceKind = ProgramScheduleSourceKind.Schedule,
                SourceId = _scheduleB.Id,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                CalendarMode = PlayoutCalendarMode.SempreAtivo,
                IsEnabled = true
            };

            await dbContext.Playouts.AddRangeAsync(target, existingOnB);
            await dbContext.SaveChangesAsync();

            dbContext.PlayoutItems.Add(new PlayoutItem
            {
                PlayoutId = 20,
                MediaItemId = _movie.Id,
                Start = DateTime.UtcNow,
                Finish = DateTime.UtcNow.AddHours(1),
                FillerKind = FillerKind.None
            });
            await dbContext.SaveChangesAsync();
        }

        while (_workerChannel.Reader.TryRead(out _)) { }

        var handler = new UpdateUniversalPlayoutHandler(
            _workerChannel.Writer,
            new PlayoutRepository(_contextFactory),
            new ChannelRepository(_contextFactory),
            new ProgramScheduleRepository(_contextFactory));
        var command = new UpdateUniversalPlayout(
            20,
            ProgramScheduleSourceKind.Schedule,
            _scheduleA.Id,
            null,
            PlayoutDeliveryMode.Loop,
            2,
            null,
            PlayoutCalendarMode.SempreAtivo,
            [],
            IsEnabled: true,
            PlaybackOrder: PlayoutPlaybackOrder.Sequencial,
            WindowEndBehavior: PlayoutWindowEndBehavior.TerminarItemAtual,
            ChannelId: _channelB.Id);

        var result = await handler.Handle(command, CancellationToken.None);
        result.IsLeft.ShouldBeTrue();
        result.LeftToSeq().Head().Value.ShouldContain("Conflito de agendamento");

        // Verificar que o playout continua no canal A e seus itens foram mantidos intactos
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            Playout? playout = await dbContext.Playouts.FirstOrDefaultAsync(p => p.Id == 20);
            playout.ShouldNotBeNull();
            playout.ChannelId.ShouldBe(_channelA.Id);

            int itemCount = await dbContext.PlayoutItems.CountAsync(pi => pi.PlayoutId == 20);
            itemCount.ShouldBe(1);
        }

        // Nenhuma mensagem de rebuild deve ter sido enviada
        var messages = new List<IBackgroundServiceRequest>();
        while (_workerChannel.Reader.TryRead(out IBackgroundServiceRequest? req))
        {
            if (req != null)
            {
                messages.Add(req);
            }
        }

        messages.OfType<BuildPlayout>().ShouldBeEmpty();
    }

    [Test]
    public void UniversalPlayoutDialog_Resx_Should_Have_100Percent_Parity()
    {
        string baseDir = AppDomain.CurrentDomain.BaseDirectory;
        string? ersatzTvDir = null;

        DirectoryInfo? current = new DirectoryInfo(baseDir);
        while (current != null)
        {
            string candidate = Path.Combine(current.FullName, "ErsatzTV");
            if (Directory.Exists(candidate) && File.Exists(Path.Combine(candidate, "ErsatzTV.csproj")))
            {
                ersatzTvDir = candidate;
                break;
            }
            current = current.Parent;
        }

        ersatzTvDir.ShouldNotBeNull();

        string neutralPath = Path.Combine(ersatzTvDir, "Locals", "Shared", "UniversalPlayoutDialog.resx");
        string ptBrPath = Path.Combine(ersatzTvDir, "Locals", "Shared", "UniversalPlayoutDialog.pt-br.resx");

        File.Exists(neutralPath).ShouldBeTrue();
        File.Exists(ptBrPath).ShouldBeTrue();

        XDocument neutralDoc = XDocument.Load(neutralPath);
        XDocument ptBrDoc = XDocument.Load(ptBrPath);

        var neutralKeys = neutralDoc.Root!.Elements("data")
            .Select(e => e.Attribute("name")!.Value)
            .ToHashSet();

        var ptBrKeys = ptBrDoc.Root!.Elements("data")
            .Select(e => e.Attribute("name")!.Value)
            .ToHashSet();

        // Paridade 100%
        neutralKeys.ShouldBe(ptBrKeys);

        // Chaves específicas de confirmação de troca de canal
        neutralKeys.ShouldContain("Title_ConfirmChangeChannel");
        neutralKeys.ShouldContain("Message_ConfirmChangeChannel");
        neutralKeys.ShouldContain("Button_ConfirmChangeChannel");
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
