using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using ErsatzTV.Application;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Scheduling;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Scheduling;
using ErsatzTV.Core.Scheduling;
using ErsatzTV.Infrastructure.Data.Repositories;
using ErsatzTV.Infrastructure;
using ErsatzTV.Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NUnit.Framework;
using Shouldly;
using Channel = ErsatzTV.Core.Domain.Channel;

namespace ErsatzTV.Tests.Playouts;

[TestFixture]
public class UniversalPlayoutTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private Channel<IBackgroundServiceRequest> _workerChannel;
    private CreateUniversalPlayoutHandler _handler;

    private Channel _testChannel;
    private ScreenLayout _testScreenLayout;
    private ProgramSchedule _testSchedule;
    private Playlist _testPlaylist;
    private Collection _testCollection;
    private LocalLibrary _testLibrary;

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
            Name = "Test 1080p Profile",
            ResolutionId = 1,
            ThreadCount = 0
        };
        await dbContext.FFmpegProfiles.AddAsync(ffmpegProfile);

        _testChannel = new Channel(Guid.NewGuid())
        {
            Id = 1,
            Number = "1.1",
            Name = "Test Universal Channel",
            FFmpegProfileId = 1,
            PlayoutMode = ChannelPlayoutMode.Continuous
        };
        await dbContext.Channels.AddAsync(_testChannel);

        _testScreenLayout = new ScreenLayout
        {
            Id = 10,
            Name = "Default Overlay Layout",
            AspectRatio = "16:9"
        };
        await dbContext.ScreenLayouts.AddAsync(_testScreenLayout);

        _testSchedule = new ProgramSchedule
        {
            Id = 20,
            Name = "24h Master Schedule"
        };
        await dbContext.ProgramSchedules.AddAsync(_testSchedule);

        _testPlaylist = new Playlist
        {
            Id = 30,
            Name = "Linear Prime Playlist"
        };
        await dbContext.Playlists.AddAsync(_testPlaylist);

        _testCollection = new Collection
        {
            Id = 40,
            Name = "Action Movies Collection"
        };
        await dbContext.Collections.AddAsync(_testCollection);

        var mediaSource = new LocalMediaSource { Id = 1 };
        await dbContext.LocalMediaSources.AddAsync(mediaSource);

        _testLibrary = new LocalLibrary
        {
            Id = 50,
            Name = "Cinema Local Library",
            MediaKind = LibraryMediaKind.Movies,
            MediaSourceId = 1,
            Paths = new List<LibraryPath> { new() { Id = 1, Path = "/media/movies" } }
        };
        await dbContext.LocalLibraries.AddAsync(_testLibrary);

        await dbContext.SaveChangesAsync();

        _workerChannel = System.Threading.Channels.Channel.CreateUnbounded<IBackgroundServiceRequest>();
        _handler = new CreateUniversalPlayoutHandler(
            _workerChannel.Writer,
            new PlayoutRepository(_contextFactory),
            new ChannelRepository(_contextFactory),
            new ProgramScheduleRepository(_contextFactory));
    }

    [TearDown]
    public async Task TearDown()
    {
        await _connection.DisposeAsync();
    }

    [Test]
    public async Task CreateUniversalPlayout_With_Library_Source_Should_Persist_And_Route_To_Items()
    {
        var command = new CreateUniversalPlayout(
            _testChannel.Id,
            ProgramScheduleSourceKind.Library,
            _testLibrary.Id,
            string.Empty,
            PlayoutDeliveryMode.Loop,
            DaysToBuild: 2,
            ScreenLayoutId: _testScreenLayout.Id,
            PlayoutCalendarMode.SempreAtivo,
            new List<PlayoutCalendarRuleDto>(),
            IsEnabled: true
        );

        var result = await _handler.Handle(command, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        int playoutId = 0;
        foreach (CreatePlayoutResponse response in result.RightToSeq())
        {
            playoutId = response.PlayoutId;
            playoutId.ShouldBeGreaterThan(0);
        }

        await using TvContext verifyContext = _contextFactory.CreateDbContext();
        Playout? playout = await verifyContext.Playouts
            .Include(p => p.CalendarRules)
            .FirstOrDefaultAsync(p => p.Id == playoutId);

        playout.ShouldNotBeNull();
        playout.ChannelId.ShouldBe(_testChannel.Id);
        playout.SourceKind.ShouldBe(ProgramScheduleSourceKind.Library);
        playout.SourceId.ShouldBe(_testLibrary.Id);
        playout.DeliveryMode.ShouldBe(PlayoutDeliveryMode.Loop);
        playout.DaysToBuild.ShouldBe(2);
        playout.ScreenLayoutId.ShouldBe(_testScreenLayout.Id);
        playout.IsEnabled.ShouldBeTrue();

        // Validar roteamento e geração de itens pela builder universal
        var mockCollectionRepo = Substitute.For<IMediaCollectionRepository>();
        var movie1 = new Movie
        {
            Id = 101,
            MediaVersions = new List<MediaVersion> { new() { Duration = TimeSpan.FromHours(1) } }
        };
        var movie2 = new Movie
        {
            Id = 102,
            MediaVersions = new List<MediaVersion> { new() { Duration = TimeSpan.FromHours(2) } }
        };
        mockCollectionRepo.GetItemsFromLibrary(_testLibrary.Id)
            .Returns(new List<MediaItem> { movie1, movie2 });

        var directBuilder = new DirectSourcePlayoutBuilder(mockCollectionRepo, NullLogger<DirectSourcePlayoutBuilder>.Instance);
        var playoutBuilder = Substitute.For<IPlayoutBuilder>();
        var sequentialBuilder = Substitute.For<ISequentialPlayoutBuilder>();
        var router = new UniversalPlayoutRouter(playoutBuilder, sequentialBuilder, directBuilder, NullLogger<UniversalPlayoutRouter>.Instance);

        var start = DateTimeOffset.UtcNow;
        var referenceData = new PlayoutReferenceData(_testChannel, [], null, [], [], TimeSpan.Zero);
        var buildResultEither = await router.RouteAndBuild(start, playout, referenceData, PlayoutBuildMode.Reset, CancellationToken.None);

        buildResultEither.IsRight.ShouldBeTrue();
        foreach (PlayoutBuildResult buildResult in buildResultEither.RightToSeq())
        {
            buildResult.AddedItems.Count.ShouldBeGreaterThan(0);
            buildResult.AddedItems.Any(i => i.MediaItemId == 101).ShouldBeTrue();
            buildResult.AddedItems.Any(i => i.MediaItemId == 102).ShouldBeTrue();
        }
    }

    [Test]
    public async Task CreateUniversalPlayout_With_Collection_Source_Should_Persist_Correctly()
    {
        var command = new CreateUniversalPlayout(
            _testChannel.Id,
            ProgramScheduleSourceKind.Collection,
            _testCollection.Id,
            string.Empty,
            PlayoutDeliveryMode.Loop,
            DaysToBuild: 3,
            ScreenLayoutId: _testScreenLayout.Id,
            PlayoutCalendarMode.SempreAtivo,
            new List<PlayoutCalendarRuleDto>(),
            IsEnabled: true,
            PlaybackOrder: PlayoutPlaybackOrder.Aleatorio
        );

        var result = await _handler.Handle(command, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        int playoutId = 0;
        foreach (CreatePlayoutResponse response in result.RightToSeq())
        {
            playoutId = response.PlayoutId;
            playoutId.ShouldBeGreaterThan(0);
        }

        await using TvContext verifyContext = _contextFactory.CreateDbContext();
        Playout? playout = await verifyContext.Playouts.FirstOrDefaultAsync(p => p.Id == playoutId);

        playout.ShouldNotBeNull();
        playout.ChannelId.ShouldBe(_testChannel.Id);
        playout.SourceKind.ShouldBe(ProgramScheduleSourceKind.Collection);
        playout.SourceId.ShouldBe(_testCollection.Id);
        playout.DeliveryMode.ShouldBe(PlayoutDeliveryMode.Loop);
        playout.PlaybackOrder.ShouldBe(PlayoutPlaybackOrder.Aleatorio);
        playout.DaysToBuild.ShouldBe(3);
    }

    [Test]
    public async Task CreateUniversalPlayout_With_Playlist_Source_Should_Persist_Correctly()
    {
        var command = new CreateUniversalPlayout(
            _testChannel.Id,
            ProgramScheduleSourceKind.Playlist,
            _testPlaylist.Id,
            string.Empty,
            PlayoutDeliveryMode.Loop,
            DaysToBuild: 1,
            ScreenLayoutId: null,
            PlayoutCalendarMode.SempreAtivo,
            new List<PlayoutCalendarRuleDto>(),
            IsEnabled: true,
            PlaybackOrder: PlayoutPlaybackOrder.Sequencial
        );

        var result = await _handler.Handle(command, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        int playoutId = 0;
        foreach (CreatePlayoutResponse response in result.RightToSeq())
        {
            playoutId = response.PlayoutId;
        }

        await using TvContext verifyContext = _contextFactory.CreateDbContext();
        Playout? playout = await verifyContext.Playouts.FirstOrDefaultAsync(p => p.Id == playoutId);

        playout.ShouldNotBeNull();
        playout.ChannelId.ShouldBe(_testChannel.Id);
        playout.SourceKind.ShouldBe(ProgramScheduleSourceKind.Playlist);
        playout.SourceId.ShouldBe(_testPlaylist.Id);
        playout.ScheduleKind.ShouldBe(PlayoutScheduleKind.Sequential);
        playout.DeliveryMode.ShouldBe(PlayoutDeliveryMode.Loop);
        playout.PlaybackOrder.ShouldBe(PlayoutPlaybackOrder.Sequencial);
    }

    [Test]
    public async Task CreateUniversalPlayout_With_Schedule_Source_Should_Persist_Correctly()
    {
        var command = new CreateUniversalPlayout(
            _testChannel.Id,
            ProgramScheduleSourceKind.Schedule,
            _testSchedule.Id,
            string.Empty,
            PlayoutDeliveryMode.Loop,
            DaysToBuild: 4,
            ScreenLayoutId: _testScreenLayout.Id,
            PlayoutCalendarMode.SempreAtivo,
            new List<PlayoutCalendarRuleDto>(),
            IsEnabled: true
        );

        var result = await _handler.Handle(command, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        int playoutId = 0;
        foreach (CreatePlayoutResponse response in result.RightToSeq())
        {
            playoutId = response.PlayoutId;
        }

        await using TvContext verifyContext = _contextFactory.CreateDbContext();
        Playout? playout = await verifyContext.Playouts.FirstOrDefaultAsync(p => p.Id == playoutId);

        playout.ShouldNotBeNull();
        playout.ChannelId.ShouldBe(_testChannel.Id);
        playout.SourceKind.ShouldBe(ProgramScheduleSourceKind.Schedule);
        playout.SourceId.ShouldBe(_testSchedule.Id);
        playout.ProgramScheduleId.ShouldBe(_testSchedule.Id);
        playout.ScheduleKind.ShouldBe(PlayoutScheduleKind.Classic);
        playout.DaysToBuild.ShouldBe(4);
    }

    [Test]
    public async Task CreateUniversalPlayout_Should_Persist_DaysToBuild_DeliveryMode_ScreenLayout_And_CalendarRules()
    {
        var startDate = new DateTimeOffset(2026, 7, 1, 0, 0, 0, TimeSpan.Zero);
        var endDate = new DateTimeOffset(2026, 7, 31, 23, 59, 59, TimeSpan.Zero);
        var startTime = new TimeSpan(18, 30, 0);
        var endTime = new TimeSpan(23, 0, 0);

        var rules = new List<PlayoutCalendarRuleDto>
        {
            new()
            {
                Index = 0,
                DaysOfWeek = CalendarDayOfWeek.Monday | CalendarDayOfWeek.Wednesday | CalendarDayOfWeek.Friday,
                StartDate = startDate,
                EndDate = endDate,
                DailyStartTime = startTime,
                DailyEndTime = endTime
            },
            new()
            {
                Index = 1,
                DaysOfWeek = CalendarDayOfWeek.Saturday | CalendarDayOfWeek.Sunday,
                DailyStartTime = new TimeSpan(12, 0, 0),
                DailyEndTime = new TimeSpan(16, 0, 0)
            }
        };

        var command = new CreateUniversalPlayout(
            _testChannel.Id,
            ProgramScheduleSourceKind.Library,
            _testLibrary.Id,
            string.Empty,
            PlayoutDeliveryMode.PlayOnce,
            DaysToBuild: 5,
            ScreenLayoutId: _testScreenLayout.Id,
            PlayoutCalendarMode.DiasDaSemana,
            rules,
            IsEnabled: false
        );

        var result = await _handler.Handle(command, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        int playoutId = 0;
        foreach (CreatePlayoutResponse response in result.RightToSeq())
        {
            playoutId = response.PlayoutId;
        }

        await using TvContext verifyContext = _contextFactory.CreateDbContext();
        Playout? playout = await verifyContext.Playouts
            .Include(p => p.CalendarRules)
            .FirstOrDefaultAsync(p => p.Id == playoutId);

        playout.ShouldNotBeNull();
        playout.DaysToBuild.ShouldBe(5);
        playout.DeliveryMode.ShouldBe(PlayoutDeliveryMode.PlayOnce);
        playout.ScreenLayoutId.ShouldBe(_testScreenLayout.Id);
        playout.CalendarMode.ShouldBe(PlayoutCalendarMode.DiasDaSemana);
        playout.IsEnabled.ShouldBeFalse();

        playout.CalendarRules.Count.ShouldBe(2);

        PlayoutCalendarRule rule1 = playout.CalendarRules.First(r => r.Index == 0);
        rule1.DaysOfWeek.ShouldBe(CalendarDayOfWeek.Monday | CalendarDayOfWeek.Wednesday | CalendarDayOfWeek.Friday);
        rule1.StartDate.ShouldBe(startDate);
        rule1.EndDate.ShouldBe(endDate);
        rule1.DailyStartTime.ShouldBe(startTime);
        rule1.DailyEndTime.ShouldBe(endTime);

        PlayoutCalendarRule rule2 = playout.CalendarRules.First(r => r.Index == 1);
        rule2.DaysOfWeek.ShouldBe(CalendarDayOfWeek.Saturday | CalendarDayOfWeek.Sunday);
        rule2.DailyStartTime.ShouldBe(new TimeSpan(12, 0, 0));
        rule2.DailyEndTime.ShouldBe(new TimeSpan(16, 0, 0));
    }

    [Test]
    public async Task CreateUniversalPlayout_With_Folder_Source_And_New_Properties_Should_Persist_Correctly()
    {
        var command = new CreateUniversalPlayout(
            _testChannel.Id,
            ProgramScheduleSourceKind.Folder,
            _testLibrary.Id,
            string.Empty,
            PlayoutDeliveryMode.Loop,
            DaysToBuild: 3,
            ScreenLayoutId: _testScreenLayout.Id,
            PlayoutCalendarMode.DatasEspecificas,
            new List<PlayoutCalendarRuleDto>(),
            IsEnabled: true,
            PlaybackOrder: PlayoutPlaybackOrder.Sequencial,
            WindowEndBehavior: PlayoutWindowEndBehavior.CortarNoHorario,
            FolderLibraryId: _testLibrary.Id,
            Folder: "Filmes/Acao",
            DailyStartTime: new TimeSpan(14, 0, 0),
            DailyEndTime: new TimeSpan(22, 0, 0),
            CompletedAt: null
        );

        var result = await _handler.Handle(command, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        int playoutId = 0;
        foreach (CreatePlayoutResponse response in result.RightToSeq())
        {
            playoutId = response.PlayoutId;
            playoutId.ShouldBeGreaterThan(0);
        }

        await using TvContext verifyContext = _contextFactory.CreateDbContext();
        Playout? playout = await verifyContext.Playouts.FirstOrDefaultAsync(p => p.Id == playoutId);

        playout.ShouldNotBeNull();
        playout.ChannelId.ShouldBe(_testChannel.Id);
        playout.SourceKind.ShouldBe(ProgramScheduleSourceKind.Folder);
        playout.SourceId.ShouldBe(_testLibrary.Id);
        playout.FolderLibraryId.ShouldBe(_testLibrary.Id);
        playout.Folder.ShouldBe("Filmes/Acao");
        playout.DeliveryMode.ShouldBe(PlayoutDeliveryMode.Loop);
        playout.PlaybackOrder.ShouldBe(PlayoutPlaybackOrder.Sequencial);
        playout.WindowEndBehavior.ShouldBe(PlayoutWindowEndBehavior.CortarNoHorario);
        playout.FimDaJanela.ShouldBe(PlayoutWindowEndBehavior.CortarNoHorario);
        playout.DailyStartTime.ShouldBe(new TimeSpan(14, 0, 0));
        playout.DailyEndTime.ShouldBe(new TimeSpan(22, 0, 0));
        playout.CompletedAt.ShouldBeNull();
        playout.CalendarMode.ShouldBe(PlayoutCalendarMode.DatasEspecificas);

        // Testar conclusão (CompletedAt)
        var completedTime = DateTimeOffset.UtcNow;
        playout.CompletedAt = completedTime;
        await verifyContext.SaveChangesAsync();

        await using TvContext verifyContext2 = _contextFactory.CreateDbContext();
        Playout? updated = await verifyContext2.Playouts.FirstOrDefaultAsync(p => p.Id == playoutId);
        updated.ShouldNotBeNull();
        updated.CompletedAt.ShouldBe(completedTime);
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
