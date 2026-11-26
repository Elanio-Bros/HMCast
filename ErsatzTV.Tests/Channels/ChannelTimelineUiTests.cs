using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Application.Channels;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Filler;
using ErsatzTV.Core.Domain.Scheduling;
using ErsatzTV.Core.Scheduling;
using ErsatzTV.Infrastructure;
using ErsatzTV.Infrastructure.Data;
using ErsatzTV.Infrastructure.Data.Repositories;
using LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Shouldly;
using Channel = ErsatzTV.Core.Domain.Channel;

namespace ErsatzTV.Tests.Channels;

[TestFixture]
public class ChannelTimelineUiTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private GetChannelTimelineHandler _channelTimelineHandler;
    private GetFuturePlayoutItemsByIdHandler _playoutDetailTimelineHandler;

    private Channel _testChannel;
    private Playout _playout1;
    private Playout _playout2;
    private Movie _movie1;
    private Movie _movie2;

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
        _channelTimelineHandler = new GetChannelTimelineHandler(new ChannelRepository(_contextFactory), new PlayoutRepository(_contextFactory));
        _playoutDetailTimelineHandler = new GetFuturePlayoutItemsByIdHandler(new PlayoutRepository(_contextFactory));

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
            Name = "Dual Timeline Channel",
            FFmpegProfileId = 1,
            Mode = ChannelMode.Television
        };
        await dbContext.Channels.AddAsync(_testChannel);

        var mediaSource = new LocalMediaSource();
        var library = new LocalLibrary
        {
            Name = "Cinema Library",
            MediaKind = LibraryMediaKind.Movies,
            MediaSource = mediaSource
        };
        var libraryPath = new LibraryPath { Path = "/media/movies", Library = library };
        await dbContext.LocalMediaSources.AddAsync(mediaSource);
        await dbContext.LocalLibraries.AddAsync(library);
        await dbContext.LibraryPaths.AddAsync(libraryPath);

        _movie1 = new Movie
        {
            LibraryPath = libraryPath,
            MovieMetadata = new List<MovieMetadata> { new() { Title = "Alpha Feature Film" } }
        };
        _movie2 = new Movie
        {
            LibraryPath = libraryPath,
            MovieMetadata = new List<MovieMetadata> { new() { Title = "Beta Sci-Fi Film" } }
        };
        await dbContext.Movies.AddRangeAsync(_movie1, _movie2);

        var schedule = new ProgramSchedule { Id = 1, Name = "Manhã Especial" };
        await dbContext.ProgramSchedules.AddAsync(schedule);

        var playlist = new Playlist { Id = 1, Name = "Tarde Sci-Fi" };
        await dbContext.Playlists.AddAsync(playlist);

        _playout1 = new Playout
        {
            Id = 10,
            ChannelId = _testChannel.Id,
            ScheduleKind = PlayoutScheduleKind.Classic,
            ProgramScheduleId = schedule.Id,
            SourceKind = ProgramScheduleSourceKind.Schedule,
            CalendarMode = PlayoutCalendarMode.SempreAtivo,
            IsEnabled = true,
            CalendarRules = []
        };

        _playout2 = new Playout
        {
            Id = 20,
            ChannelId = _testChannel.Id,
            ScheduleKind = PlayoutScheduleKind.Sequential,
            SourceKind = ProgramScheduleSourceKind.Playlist,
            SourceId = playlist.Id,
            CalendarMode = PlayoutCalendarMode.DiasDaSemana,
            DailyStartTime = TimeSpan.FromHours(12),
            DailyEndTime = TimeSpan.FromHours(13),
            IsEnabled = true,
            CalendarRules = new List<PlayoutCalendarRule>
            {
                new()
                {
                    DaysOfWeek = CalendarDayOfWeek.Monday,
                    DailyStartTime = TimeSpan.FromHours(12),
                    DailyEndTime = TimeSpan.FromHours(13)
                }
            }
        };

        await dbContext.Playouts.AddRangeAsync(_playout1, _playout2);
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
    public async Task GetChannelTimeline_ShouldReturnUnifiedSequence_WithSourceIdentificationAndGaps()
    {
        TimeSpan localOffset = DateTimeOffset.Now.Offset;
        var baseDate = new DateTimeOffset(2026, 6, 1, 10, 0, 0, localOffset);

        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            // Playout 1: 10:00 - 11:30 (Alpha)
            var item1 = new PlayoutItem
            {
                PlayoutId = _playout1.Id,
                MediaItemId = _movie1.Id,
                Start = baseDate.ToUniversalTime().DateTime,
                Finish = baseDate.AddMinutes(90).ToUniversalTime().DateTime,
                FillerKind = FillerKind.None
            };

            // Playout 2: 12:00 - 13:00 (Beta) -> Há um gap de 11:30 às 12:00
            var item2 = new PlayoutItem
            {
                PlayoutId = _playout2.Id,
                MediaItemId = _movie2.Id,
                Start = baseDate.AddMinutes(120).ToUniversalTime().DateTime,
                Finish = baseDate.AddMinutes(180).ToUniversalTime().DateTime,
                FillerKind = FillerKind.None
            };

            await dbContext.PlayoutItems.AddRangeAsync(item1, item2);
            await dbContext.SaveChangesAsync();
        }

        var query = new GetChannelTimeline(
            _testChannel.Id,
            baseDate,
            baseDate.AddHours(4),
            PageNumber: 1,
            PageSize: 50);

        PagedChannelTimelineViewModel result = await _channelTimelineHandler.Handle(query, CancellationToken.None);

        result.ShouldNotBeNull();
        result.TotalCount.ShouldBeGreaterThanOrEqualTo(3);

        // 1. Primeiro item: Movie Alpha do Playout 1 (Manhã Especial)
        ChannelTimelineItemViewModel alphaItem = result.Items[0];
        alphaItem.Title.ShouldBe("Alpha Feature Film");
        alphaItem.PlayoutId.ShouldBe(_playout1.Id);
        alphaItem.PlayoutName.ShouldBe("Manhã Especial");
        alphaItem.IsGap.ShouldBeFalse();

        // 2. Segundo item: Lacuna / Sem fallback entre 11:30 e 12:00
        ChannelTimelineItemViewModel gapItem = result.Items[1];
        gapItem.IsGap.ShouldBeTrue();
        gapItem.Title.ShouldBe("Sem fallback: o canal mostrará a tela de erro");
        gapItem.PlayoutId.ShouldBeNull();
        gapItem.Start.ShouldBe(baseDate.AddMinutes(90));
        gapItem.Finish.ShouldBe(baseDate.AddMinutes(120));

        // 3. Terceiro item: Movie Beta do Playout 2 (Tarde Sci-Fi)
        ChannelTimelineItemViewModel betaItem = result.Items[2];
        betaItem.Title.ShouldBe("Beta Sci-Fi Film");
        betaItem.PlayoutId.ShouldBe(_playout2.Id);
        betaItem.PlayoutSourceTitle.ShouldBe("Tarde Sci-Fi");
        betaItem.IsGap.ShouldBeFalse();
    }

    [Test]
    public async Task GetFuturePlayoutItemsById_ShouldReturnOnlyItemsForSpecificPlayout()
    {
        var futureDate = DateTimeOffset.UtcNow.AddMinutes(10);

        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var item1 = new PlayoutItem
            {
                PlayoutId = _playout1.Id,
                MediaItemId = _movie1.Id,
                Start = futureDate.UtcDateTime,
                Finish = futureDate.AddHours(1).UtcDateTime,
                FillerKind = FillerKind.None
            };

            var item2 = new PlayoutItem
            {
                PlayoutId = _playout2.Id,
                MediaItemId = _movie2.Id,
                Start = futureDate.AddHours(2).UtcDateTime,
                Finish = futureDate.AddHours(3).UtcDateTime,
                FillerKind = FillerKind.None
            };

            await dbContext.PlayoutItems.AddRangeAsync(item1, item2);
            await dbContext.SaveChangesAsync();
        }

        // Timeline isolada do Playout 1
        var query1 = new GetFuturePlayoutItemsById(_playout1.Id, ShowFiller: true, PageNum: 0, PageSize: 10);
        PagedPlayoutItemsViewModel result1 = await _playoutDetailTimelineHandler.Handle(query1, CancellationToken.None);

        result1.TotalCount.ShouldBe(1);
        result1.Page[0].Title.ShouldBe("Alpha Feature Film");

        // Timeline isolada do Playout 2
        var query2 = new GetFuturePlayoutItemsById(_playout2.Id, ShowFiller: true, PageNum: 0, PageSize: 10);
        PagedPlayoutItemsViewModel result2 = await _playoutDetailTimelineHandler.Handle(query2, CancellationToken.None);

        result2.TotalCount.ShouldBe(1);
        result2.Page[0].Title.ShouldBe("Beta Sci-Fi Film");
    }

    [Test]
    public async Task PlayoutNameViewModel_ShouldContainChannelId_ForHeaderChannelTimelineAction()
    {
        var calendarEvaluator = new PlayoutCalendarEvaluator();
        var handler = new GetPagedPlayoutsHandler(
            new PlayoutRepository(_contextFactory),
            new ChannelRepository(_contextFactory),
            calendarEvaluator);

        PagedPlayoutsViewModel result = await handler.Handle(new GetPagedPlayouts(null, 0, 10), CancellationToken.None);

        result.Page.Count.ShouldBe(2);
        result.Page.All(p => p.ChannelId == _testChannel.Id).ShouldBeTrue();
        result.Page.All(p => p.ChannelNumber == "1.1").ShouldBeTrue();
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
