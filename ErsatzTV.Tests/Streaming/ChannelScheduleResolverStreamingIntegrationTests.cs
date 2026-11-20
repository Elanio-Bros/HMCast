using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CliWrap;
using ErsatzTV.Application.Streaming;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Filler;
using ErsatzTV.Core.Domain.Scheduling;
using ErsatzTV.Core.Errors;
using ErsatzTV.Core.FFmpeg.Engine;
using ErsatzTV.Core.Interfaces.FFmpeg;
using ErsatzTV.Core.Interfaces.Metadata;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Scheduling;
using ErsatzTV.Core.Interfaces.Streaming;
using ErsatzTV.Core.Scheduling;
using ErsatzTV.Core.Streaming;
using ErsatzTV.Core.FFmpeg.Engine.State;
using ErsatzTV.Infrastructure;
using ErsatzTV.Infrastructure.Data;
using ErsatzTV.Infrastructure.Scheduling;
using ErsatzTV.Infrastructure.Streaming;
using LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NUnit.Framework;
using Shouldly;
using DomainMediaStream = ErsatzTV.Core.Domain.MediaStream;
using ErsatzTV.Core.FFmpeg;

namespace ErsatzTV.Tests.Streaming;

[TestFixture]
public class ChannelScheduleResolverStreamingIntegrationTests
{
    private SqliteConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private IFFmpegProcessService _ffmpegProcessService;
    private IExternalJsonPlayoutItemProvider _externalJsonPlayoutItemProvider;
    private ISongVideoGenerator _songVideoGenerator;
    private IMusicVideoCreditsGenerator _musicVideoCreditsGenerator;
    private IDynamicPlayoutItemService _dynamicPlayoutItemService;
    private IScreenLayoutEngine _screenLayoutEngine;
    private IChannelPreCacheService _channelPreCacheService;
    private IPlayoutCalendarEvaluator _playoutCalendarEvaluator;
    private ChannelFallbackSlateService _slateService;

    private string _tempVideoFile1;
    private string _tempVideoFile2;
    private int _ffmpegProfileId;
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

        await using TvContext db = _contextFactory.CreateDbContext();
        await db.Database.EnsureCreatedAsync();

        string currentExe = Environment.ProcessPath ?? typeof(ChannelScheduleResolverStreamingIntegrationTests).Assembly.Location;
        await db.ConfigElements.AddAsync(new ConfigElement { Key = ConfigElementKey.FFmpegPath.Key, Value = currentExe });
        await db.ConfigElements.AddAsync(new ConfigElement { Key = ConfigElementKey.FFprobePath.Key, Value = currentExe });

        var resolution = new Resolution { Name = "1920x1080", Width = 1920, Height = 1080 };
        var ffmpegProfile = new FFmpegProfile
        {
            Name = "1080p FHD",
            ThreadCount = 0,
            Resolution = resolution
        };
        await db.FFmpegProfiles.AddAsync(ffmpegProfile);

        _tempVideoFile1 = Path.GetTempFileName();
        _tempVideoFile2 = Path.GetTempFileName();

        var mediaSource = new LocalMediaSource();
        var library = new LocalLibrary
        {
            Name = "Test Library",
            MediaKind = LibraryMediaKind.Movies,
            MediaSource = mediaSource
        };
        var libraryPath = new LibraryPath { Path = "/media/movies", Library = library };
        await db.LocalMediaSources.AddAsync(mediaSource);
        await db.LocalLibraries.AddAsync(library);
        await db.LibraryPaths.AddAsync(libraryPath);

        _movie1 = new Movie
        {
            LibraryPath = libraryPath,
            MediaVersions =
            [
                new MediaVersion
                {
                    Streams = [new DomainMediaStream { MediaStreamKind = MediaStreamKind.Video, Index = 0, Codec = "h264" }],
                    MediaFiles = [new MediaFile { Path = _tempVideoFile1, PathHash = "hash-video-1" }]
                }
            ],
            MovieMetadata = [new MovieMetadata { Title = "Movie One (Weekday Loop)" }]
        };
        await db.Movies.AddAsync(_movie1);

        _movie2 = new Movie
        {
            LibraryPath = libraryPath,
            MediaVersions =
            [
                new MediaVersion
                {
                    Streams = [new DomainMediaStream { MediaStreamKind = MediaStreamKind.Video, Index = 0, Codec = "h264" }],
                    MediaFiles = [new MediaFile { Path = _tempVideoFile2, PathHash = "hash-video-2" }]
                }
            ],
            MovieMetadata = [new MovieMetadata { Title = "Movie Two (Special / PlayOnce)" }]
        };
        await db.Movies.AddAsync(_movie2);

        await db.SaveChangesAsync();
        _ffmpegProfileId = ffmpegProfile.Id;

        var mediaCollectionRepo = Substitute.For<IMediaCollectionRepository>();
        _slateService = new ChannelFallbackSlateService(mediaCollectionRepo, NullLogger<ChannelFallbackSlateService>.Instance);

        _externalJsonPlayoutItemProvider = Substitute.For<IExternalJsonPlayoutItemProvider>();
        _externalJsonPlayoutItemProvider.CheckForExternalJson(Arg.Any<Channel>(), Arg.Any<DateTimeOffset>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Either<BaseError, PlayoutItemWithPath>>(new UnableToLocatePlayoutItem()));

        _songVideoGenerator = Substitute.For<ISongVideoGenerator>();
        _musicVideoCreditsGenerator = Substitute.For<IMusicVideoCreditsGenerator>();

        _dynamicPlayoutItemService = Substitute.For<IDynamicPlayoutItemService>();
        _dynamicPlayoutItemService.CheckForFallback(Arg.Any<TvContext>(), Arg.Any<Channel>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Either<BaseError, PlayoutItemWithPath>>(new UnableToLocatePlayoutItem()));
        _dynamicPlayoutItemService.ValidatePlayoutItemPath(Arg.Any<TvContext>(), Arg.Any<PlayoutItem>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                var pi = callInfo.Arg<PlayoutItem>();
                string path = pi.MediaItemId == _movie1.Id ? _tempVideoFile1 : _tempVideoFile2;
                return Task.FromResult<Either<BaseError, PlayoutItemWithPath>>(new PlayoutItemWithPath(pi, path));
            });

        _screenLayoutEngine = Substitute.For<IScreenLayoutEngine>();

        _channelPreCacheService = Substitute.For<IChannelPreCacheService>();
        _channelPreCacheService.GetPreCachedSession(Arg.Any<string>())
            .Returns(Option<PreCachedChannelSession>.None);

        _ffmpegProcessService = Substitute.For<IFFmpegProcessService>();
        _ffmpegProcessService.ForPlayoutItem(
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<bool>(),
                Arg.Any<Channel>(),
                Arg.Any<MediaItemVideoVersion>(),
                Arg.Any<MediaItemAudioVersion>(),
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<Func<FFmpegPlaybackSettings, Task<List<Subtitle>>>>(),
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<ChannelSubtitleMode>(),
                Arg.Any<DateTimeOffset>(),
                Arg.Any<DateTimeOffset>(),
                Arg.Any<DateTimeOffset>(),
                Arg.Any<TimeSpan>(),
                Arg.Any<List<PlayoutItemGraphicsElement>>(),
                Arg.Any<string>(),
                Arg.Any<VaapiDriver>(),
                Arg.Any<string>(),
                Arg.Any<Option<int>>(),
                Arg.Any<bool>(),
                Arg.Any<StreamInputKind>(),
                Arg.Any<FillerKind>(),
                Arg.Any<TimeSpan>(),
                Arg.Any<DateTimeOffset>(),
                Arg.Any<IList<Tuple<TimeSpan, TimeSpan>>>(),
                Arg.Any<TimeSpan>(),
                Arg.Any<Option<FrameRate>>(),
                Arg.Any<Option<string>>(),
                Arg.Any<Action<FFmpegPipeline>>(),
                Arg.Any<bool>(),
                Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                return Task.FromResult(new PlayoutItemResult(
                    Cli.Wrap("cmd").WithArguments(["/c", "echo", "playout"]),
                    Option<GraphicsEngineContext>.None,
                    _movie1.Id));
            });

        // PlayoutCalendarEvaluator real, delegando ao ChannelScheduleResolver
        _playoutCalendarEvaluator = new PlayoutCalendarEvaluator();
    }

    [TearDown]
    public async Task TearDown()
    {
        if (File.Exists(_tempVideoFile1))
        {
            try { File.Delete(_tempVideoFile1); } catch { }
        }

        if (File.Exists(_tempVideoFile2))
        {
            try { File.Delete(_tempVideoFile2); } catch { }
        }

        if (_connection != null)
        {
            await _connection.DisposeAsync();
        }
    }

    [Test]
    public async Task Streaming_Should_Select_Level4_DateWithYear_Over_Level2_Weekdays_On_ChristmasEve()
    {
        int channelId;
        int playout1Id;
        int playout2Id;

        var startWindow = new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero);
        var endWindow = new DateTimeOffset(2026, 12, 25, 0, 0, 0, TimeSpan.Zero);
        var queryTime = new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var channel = new Channel(Guid.NewGuid())
            {
                Number = "50.1",
                Name = "Holiday Channel",
                FFmpegProfileId = _ffmpegProfileId,
                Mode = ChannelMode.Television,
                StreamingMode = StreamingMode.HttpLiveStreamingSegmenter
            };
            await db.Channels.AddAsync(channel);
            await db.SaveChangesAsync();
            channelId = channel.Id;

            // Playout 1: Nível 2 (Dias da Semana: Quinta-feira, Loop)
            var p1 = new Playout
            {
                ChannelId = channelId,
                IsEnabled = true,
                CalendarMode = PlayoutCalendarMode.DiasDaSemana,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                CalendarRules = new List<PlayoutCalendarRule>
                {
                    new() { DaysOfWeek = CalendarDayOfWeek.Thursday }
                }
            };
            await db.Playouts.AddAsync(p1);
            await db.SaveChangesAsync();
            playout1Id = p1.Id;

            // Playout 2: Nível 4 (Datas com ano: 2026-12-24, Quinta-feira)
            var p2 = new Playout
            {
                ChannelId = channelId,
                IsEnabled = true,
                CalendarMode = PlayoutCalendarMode.DatasEspecificas,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                CalendarRules = new List<PlayoutCalendarRule>
                {
                    new()
                    {
                        StartDate = startWindow,
                        EndDate = new DateTimeOffset(2026, 12, 24, 23, 59, 59, TimeSpan.Zero),
                        DaysOfWeek = CalendarDayOfWeek.All
                    }
                }
            };
            await db.Playouts.AddAsync(p2);
            await db.SaveChangesAsync();
            playout2Id = p2.Id;

            // Item para o Playout 1
            await db.PlayoutItems.AddAsync(new PlayoutItem
            {
                PlayoutId = playout1Id,
                MediaItemId = _movie1.Id,
                Start = startWindow.DateTime,
                Finish = endWindow.DateTime
            });

            // Item para o Playout 2
            await db.PlayoutItems.AddAsync(new PlayoutItem
            {
                PlayoutId = playout2Id,
                MediaItemId = _movie2.Id,
                Start = startWindow.DateTime,
                Finish = endWindow.DateTime
            });

            await db.SaveChangesAsync();
        }

        var handler = CreateHandler();
        var request = BuildRequest("50.1", queryTime);

        Either<BaseError, PlayoutItemProcessModel> result = await handler.Handle(request, CancellationToken.None);

        result.IsRight.ShouldBeTrue();

        // O FFmpegProcessService deve ter sido chamado com o vídeo do Playout 2 (_tempVideoFile2), provando que o nível 4 venceu o nível 2!
        await _ffmpegProcessService.Received().ForPlayoutItem(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<bool>(),
            Arg.Any<Channel>(),
            Arg.Any<MediaItemVideoVersion>(),
            Arg.Any<MediaItemAudioVersion>(),
            Arg.Is<string>(v => v == _tempVideoFile2),
            Arg.Is<string>(a => a == _tempVideoFile2),
            Arg.Any<Func<FFmpegPlaybackSettings, Task<List<Subtitle>>>>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<ChannelSubtitleMode>(),
            Arg.Any<DateTimeOffset>(),
            Arg.Any<DateTimeOffset>(),
            Arg.Any<DateTimeOffset>(),
            Arg.Any<TimeSpan>(),
            Arg.Any<List<PlayoutItemGraphicsElement>>(),
            Arg.Any<string>(),
            Arg.Any<VaapiDriver>(),
            Arg.Any<string>(),
            Arg.Any<Option<int>>(),
            Arg.Any<bool>(),
            Arg.Any<StreamInputKind>(),
            Arg.Any<FillerKind>(),
            Arg.Any<TimeSpan>(),
            Arg.Any<DateTimeOffset>(),
            Arg.Any<IList<Tuple<TimeSpan, TimeSpan>>>(),
            Arg.Any<TimeSpan>(),
            Arg.Any<Option<FrameRate>>(),
            Arg.Any<Option<string>>(),
            Arg.Any<Action<FFmpegPipeline>>(),
            Arg.Any<bool>(),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Streaming_Should_Prioritize_PlayOnce_Over_Loop_On_Same_Level_And_Switch_To_Loop_After_Completion()
    {
        int channelId;
        int loopPlayoutId;
        int playOncePlayoutId;

        // 2026-12-16 é uma quarta-feira
        var startWindow = new DateTimeOffset(2026, 12, 16, 0, 0, 0, TimeSpan.Zero);
        var endWindow = new DateTimeOffset(2026, 12, 17, 0, 0, 0, TimeSpan.Zero);
        var queryTime = new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var channel = new Channel(Guid.NewGuid())
            {
                Number = "60.1",
                Name = "PlayOnce vs Loop Channel",
                FFmpegProfileId = _ffmpegProfileId,
                Mode = ChannelMode.Television,
                StreamingMode = StreamingMode.HttpLiveStreamingSegmenter
            };
            await db.Channels.AddAsync(channel);
            await db.SaveChangesAsync();
            channelId = channel.Id;

            // Playout 1 (inserido primeiro): Loop Seg-Sex
            var loop = new Playout
            {
                ChannelId = channelId,
                IsEnabled = true,
                CalendarMode = PlayoutCalendarMode.DiasDaSemana,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                CalendarRules = new List<PlayoutCalendarRule>
                {
                    new() { DaysOfWeek = CalendarDayOfWeek.Wednesday }
                }
            };
            await db.Playouts.AddAsync(loop);
            await db.SaveChangesAsync();
            loopPlayoutId = loop.Id;

            // Playout 2 (inserido depois): PlayOnce Seg-Sex (não concluído)
            var playOnce = new Playout
            {
                ChannelId = channelId,
                IsEnabled = true,
                CalendarMode = PlayoutCalendarMode.DiasDaSemana,
                DeliveryMode = PlayoutDeliveryMode.PlayOnce,
                CompletedAt = null,
                CalendarRules = new List<PlayoutCalendarRule>
                {
                    new() { DaysOfWeek = CalendarDayOfWeek.Wednesday }
                }
            };
            await db.Playouts.AddAsync(playOnce);
            await db.SaveChangesAsync();
            playOncePlayoutId = playOnce.Id;

            // Item para o Loop
            await db.PlayoutItems.AddAsync(new PlayoutItem
            {
                PlayoutId = loopPlayoutId,
                MediaItemId = _movie1.Id,
                Start = startWindow.DateTime,
                Finish = endWindow.DateTime
            });

            // Item para o PlayOnce
            await db.PlayoutItems.AddAsync(new PlayoutItem
            {
                PlayoutId = playOncePlayoutId,
                MediaItemId = _movie2.Id,
                Start = startWindow.DateTime,
                Finish = endWindow.DateTime
            });

            await db.SaveChangesAsync();
        }

        var handler = CreateHandler();
        var request = BuildRequest("60.1", queryTime);

        // 1. Antes da conclusão: PlayOnce vai ao ar primeiro (mesmo tendo Id maior e sido inserido depois!)
        Either<BaseError, PlayoutItemProcessModel> resultBefore = await handler.Handle(request, CancellationToken.None);
        resultBefore.IsRight.ShouldBeTrue();

        await _ffmpegProcessService.Received().ForPlayoutItem(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<bool>(),
            Arg.Any<Channel>(),
            Arg.Any<MediaItemVideoVersion>(),
            Arg.Any<MediaItemAudioVersion>(),
            Arg.Is<string>(v => v == _tempVideoFile2),
            Arg.Is<string>(a => a == _tempVideoFile2),
            Arg.Any<Func<FFmpegPlaybackSettings, Task<List<Subtitle>>>>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<ChannelSubtitleMode>(),
            Arg.Any<DateTimeOffset>(),
            Arg.Any<DateTimeOffset>(),
            Arg.Any<DateTimeOffset>(),
            Arg.Any<TimeSpan>(),
            Arg.Any<List<PlayoutItemGraphicsElement>>(),
            Arg.Any<string>(),
            Arg.Any<VaapiDriver>(),
            Arg.Any<string>(),
            Arg.Any<Option<int>>(),
            Arg.Any<bool>(),
            Arg.Any<StreamInputKind>(),
            Arg.Any<FillerKind>(),
            Arg.Any<TimeSpan>(),
            Arg.Any<DateTimeOffset>(),
            Arg.Any<IList<Tuple<TimeSpan, TimeSpan>>>(),
            Arg.Any<TimeSpan>(),
            Arg.Any<Option<FrameRate>>(),
            Arg.Any<Option<string>>(),
            Arg.Any<Action<FFmpegPipeline>>(),
            Arg.Any<bool>(),
            Arg.Any<CancellationToken>());

        _ffmpegProcessService.ClearReceivedCalls();

        // 2. Marcar PlayOnce como concluído
        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            Playout? p = await db.Playouts.FindAsync(playOncePlayoutId);
            p!.CompletedAt = queryTime;
            await db.SaveChangesAsync();
        }

        // 3. Após conclusão: PlayOnce sai da fila e o Loop assume!
        Either<BaseError, PlayoutItemProcessModel> resultAfter = await handler.Handle(request, CancellationToken.None);
        resultAfter.IsRight.ShouldBeTrue();

        await _ffmpegProcessService.Received().ForPlayoutItem(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<bool>(),
            Arg.Any<Channel>(),
            Arg.Any<MediaItemVideoVersion>(),
            Arg.Any<MediaItemAudioVersion>(),
            Arg.Is<string>(v => v == _tempVideoFile1),
            Arg.Is<string>(a => a == _tempVideoFile1),
            Arg.Any<Func<FFmpegPlaybackSettings, Task<List<Subtitle>>>>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<ChannelSubtitleMode>(),
            Arg.Any<DateTimeOffset>(),
            Arg.Any<DateTimeOffset>(),
            Arg.Any<DateTimeOffset>(),
            Arg.Any<TimeSpan>(),
            Arg.Any<List<PlayoutItemGraphicsElement>>(),
            Arg.Any<string>(),
            Arg.Any<VaapiDriver>(),
            Arg.Any<string>(),
            Arg.Any<Option<int>>(),
            Arg.Any<bool>(),
            Arg.Any<StreamInputKind>(),
            Arg.Any<FillerKind>(),
            Arg.Any<TimeSpan>(),
            Arg.Any<DateTimeOffset>(),
            Arg.Any<IList<Tuple<TimeSpan, TimeSpan>>>(),
            Arg.Any<TimeSpan>(),
            Arg.Any<Option<FrameRate>>(),
            Arg.Any<Option<string>>(),
            Arg.Any<Action<FFmpegPipeline>>(),
            Arg.Any<bool>(),
            Arg.Any<CancellationToken>());
    }

    private GetPlayoutItemProcessByChannelNumberHandler CreateHandler() =>
        new(
            _contextFactory,
            _ffmpegProcessService,
            _externalJsonPlayoutItemProvider,
            _songVideoGenerator,
            _musicVideoCreditsGenerator,
            _dynamicPlayoutItemService,
            _slateService,
            _screenLayoutEngine,
            _channelPreCacheService,
            _playoutCalendarEvaluator,
            NullLogger<GetPlayoutItemProcessByChannelNumberHandler>.Instance);

    private static GetPlayoutItemProcessByChannelNumber BuildRequest(string channelNumber, DateTimeOffset now) =>
        new(
            channelNumber,
            StreamingMode.HttpLiveStreamingSegmenter,
            now,
            false,
            false,
            now,
            TimeSpan.Zero,
            Option<FrameRate>.None,
            false,
            Option<int>.None);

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
