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
public class PlayoutWindowEndBehaviorStreamingIntegrationTests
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

        string currentExe = Environment.ProcessPath ?? typeof(PlayoutWindowEndBehaviorStreamingIntegrationTests).Assembly.Location;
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
            MovieMetadata = [new MovieMetadata { Title = "Movie One (Long Item)" }]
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
            MovieMetadata = [new MovieMetadata { Title = "Movie Two (Next Playout)" }]
        };
        await db.Movies.AddAsync(_movie2);

        await db.SaveChangesAsync();
        _ffmpegProfileId = ffmpegProfile.Id;

        var mediaCollectionRepo = Substitute.For<IMediaCollectionRepository>();
        mediaCollectionRepo.GetMovie(_movie1.Id).Returns(Task.FromResult(new List<Movie> { _movie1 }));
        mediaCollectionRepo.GetMovie(_movie2.Id).Returns(Task.FromResult(new List<Movie> { _movie2 }));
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
                var mediaItem = callInfo.Arg<MediaItemVideoVersion>().MediaItem;
                return Task.FromResult(new PlayoutItemResult(
                    Cli.Wrap("cmd").WithArguments(["/c", "echo", "playout"]),
                    Option<GraphicsEngineContext>.None,
                    mediaItem?.Id ?? _movie1.Id));
            });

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
    public async Task Streaming_When_CortarNoHorario_Should_Limit_Until_To_WindowEnd_18_00()
    {
        // Janela termina às 18:00 e o item acaba às 18:10:
        // Com CortarNoHorario: devolve Until = 18:00.
        DateTimeOffset itemStart = new(2026, 11, 16, 17, 0, 0, TimeSpan.Zero);
        DateTimeOffset itemFinish = new(2026, 11, 16, 18, 10, 0, TimeSpan.Zero);
        DateTimeOffset windowEnd = new(2026, 11, 16, 18, 0, 0, TimeSpan.Zero);
        DateTimeOffset queryTime = new(2026, 11, 16, 17, 50, 0, TimeSpan.Zero);

        int channelId;
        int playoutId;

        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var channel = new Channel(Guid.NewGuid())
            {
                Number = "10.1",
                Name = "Cut Channel",
                FFmpegProfileId = _ffmpegProfileId,
                Mode = ChannelMode.Television,
                StreamingMode = StreamingMode.HttpLiveStreamingSegmenter
            };
            await db.Channels.AddAsync(channel);
            await db.SaveChangesAsync();
            channelId = channel.Id;

            // Playout com janela diária até 18:00 e WindowEndBehavior = CortarNoHorario
            var playout = new Playout
            {
                ChannelId = channelId,
                IsEnabled = true,
                CalendarMode = PlayoutCalendarMode.DiasDaSemana,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                WindowEndBehavior = PlayoutWindowEndBehavior.CortarNoHorario,
                DailyStartTime = TimeSpan.FromHours(14),
                DailyEndTime = TimeSpan.FromHours(18),
                CalendarRules =
                [
                    new PlayoutCalendarRule
                    {
                        DaysOfWeek = CalendarDayOfWeek.All,
                        DailyStartTime = TimeSpan.FromHours(14),
                        DailyEndTime = TimeSpan.FromHours(18)
                    }
                ]
            };
            await db.Playouts.AddAsync(playout);
            await db.SaveChangesAsync();
            playoutId = playout.Id;

            await db.PlayoutItems.AddAsync(new PlayoutItem
            {
                PlayoutId = playoutId,
                MediaItemId = _movie1.Id,
                Start = itemStart.UtcDateTime,
                Finish = itemFinish.UtcDateTime,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromMinutes(70)
            });
            await db.SaveChangesAsync();
        }

        var handler = CreateHandler();
        var request = BuildRequest("10.1", queryTime, hlsRealtime: true);

        Either<BaseError, PlayoutItemProcessModel> result = await handler.Handle(request, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        PlayoutItemProcessModel processModel = (PlayoutItemProcessModel)result;

        // Comprova critério do TASKS.md: Cortar devolve Until = 18:00
        processModel.Until.ToUniversalTime().ShouldBe(windowEnd.ToUniversalTime());
        processModel.Until.ToUniversalTime().ShouldNotBe(itemFinish.ToUniversalTime());

        // Comprova que o processo FFmpeg foi configurado com finish = 18:00 e não 18:10
        await _ffmpegProcessService.Received().ForPlayoutItem(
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
            Arg.Is<DateTimeOffset>(f => f.ToUniversalTime() == windowEnd.ToUniversalTime()),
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
    public async Task Streaming_When_TerminarItemAtual_Should_Allow_Until_To_Finish_18_10()
    {
        // Janela termina às 18:00 e o item acaba às 18:10:
        // Com TerminarItemAtual: devolve Until = 18:10.
        DateTimeOffset itemStart = new(2026, 11, 16, 17, 0, 0, TimeSpan.Zero);
        DateTimeOffset itemFinish = new(2026, 11, 16, 18, 10, 0, TimeSpan.Zero);
        DateTimeOffset windowEnd = new(2026, 11, 16, 18, 0, 0, TimeSpan.Zero);
        DateTimeOffset queryTime = new(2026, 11, 16, 17, 50, 0, TimeSpan.Zero);

        int channelId;
        int playoutId;

        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var channel = new Channel(Guid.NewGuid())
            {
                Number = "20.1",
                Name = "Finish Channel",
                FFmpegProfileId = _ffmpegProfileId,
                Mode = ChannelMode.Television,
                StreamingMode = StreamingMode.HttpLiveStreamingSegmenter
            };
            await db.Channels.AddAsync(channel);
            await db.SaveChangesAsync();
            channelId = channel.Id;

            // Playout com janela diária até 18:00 e WindowEndBehavior = TerminarItemAtual (padrão)
            var playout = new Playout
            {
                ChannelId = channelId,
                IsEnabled = true,
                CalendarMode = PlayoutCalendarMode.DiasDaSemana,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                WindowEndBehavior = PlayoutWindowEndBehavior.TerminarItemAtual,
                DailyStartTime = TimeSpan.FromHours(14),
                DailyEndTime = TimeSpan.FromHours(18),
                CalendarRules =
                [
                    new PlayoutCalendarRule
                    {
                        DaysOfWeek = CalendarDayOfWeek.All,
                        DailyStartTime = TimeSpan.FromHours(14),
                        DailyEndTime = TimeSpan.FromHours(18)
                    }
                ]
            };
            await db.Playouts.AddAsync(playout);
            await db.SaveChangesAsync();
            playoutId = playout.Id;

            await db.PlayoutItems.AddAsync(new PlayoutItem
            {
                PlayoutId = playoutId,
                MediaItemId = _movie1.Id,
                Start = itemStart.UtcDateTime,
                Finish = itemFinish.UtcDateTime,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromMinutes(70)
            });
            await db.SaveChangesAsync();
        }

        var handler = CreateHandler();
        var request = BuildRequest("20.1", queryTime, hlsRealtime: true);

        Either<BaseError, PlayoutItemProcessModel> result = await handler.Handle(request, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        PlayoutItemProcessModel processModel = (PlayoutItemProcessModel)result;

        // Comprova critério do TASKS.md: Terminar devolve Until = 18:10
        processModel.Until.ToUniversalTime().ShouldBe(itemFinish.ToUniversalTime());
        processModel.Until.ToUniversalTime().ShouldNotBe(windowEnd.ToUniversalTime());

        // Comprova que o processo FFmpeg foi configurado com finish = 18:10 (fim natural do item)
        await _ffmpegProcessService.Received().ForPlayoutItem(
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
            Arg.Is<DateTimeOffset>(f => f.ToUniversalTime() == itemFinish.ToUniversalTime()),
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
    public async Task Streaming_After_WindowEnd_Should_Transition_To_Next_Playout()
    {
        // Playout 1: 14:00 às 18:00 (CortarNoHorario), tocando Movie 1 até 18:10
        // Playout 2: 18:00 às 22:00, tocando Movie 2
        // Às 18:00 (fim da janela de Playout 1), o pipeline deve resolver o Playout 2 e seu item Movie 2
        DateTimeOffset day = new(2026, 11, 16, 0, 0, 0, TimeSpan.Zero);
        DateTimeOffset transitionTime = day.AddHours(18);

        int channelId;
        int playout1Id;
        int playout2Id;

        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var channel = new Channel(Guid.NewGuid())
            {
                Number = "30.1",
                Name = "Transition Channel",
                FFmpegProfileId = _ffmpegProfileId,
                Mode = ChannelMode.Television,
                StreamingMode = StreamingMode.HttpLiveStreamingSegmenter
            };
            await db.Channels.AddAsync(channel);
            await db.SaveChangesAsync();
            channelId = channel.Id;

            // Playout 1: 14:00 - 18:00
            var p1 = new Playout
            {
                ChannelId = channelId,
                IsEnabled = true,
                CalendarMode = PlayoutCalendarMode.DiasDaSemana,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                WindowEndBehavior = PlayoutWindowEndBehavior.CortarNoHorario,
                DailyStartTime = TimeSpan.FromHours(14),
                DailyEndTime = TimeSpan.FromHours(18),
                CalendarRules =
                [
                    new PlayoutCalendarRule
                    {
                        DaysOfWeek = CalendarDayOfWeek.All,
                        DailyStartTime = TimeSpan.FromHours(14),
                        DailyEndTime = TimeSpan.FromHours(18)
                    }
                ]
            };
            await db.Playouts.AddAsync(p1);

            // Playout 2: 18:00 - 22:00
            var p2 = new Playout
            {
                ChannelId = channelId,
                IsEnabled = true,
                CalendarMode = PlayoutCalendarMode.DiasDaSemana,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                WindowEndBehavior = PlayoutWindowEndBehavior.CortarNoHorario,
                DailyStartTime = TimeSpan.FromHours(18),
                DailyEndTime = TimeSpan.FromHours(22),
                CalendarRules =
                [
                    new PlayoutCalendarRule
                    {
                        DaysOfWeek = CalendarDayOfWeek.All,
                        DailyStartTime = TimeSpan.FromHours(18),
                        DailyEndTime = TimeSpan.FromHours(22)
                    }
                ]
            };
            await db.Playouts.AddAsync(p2);
            await db.SaveChangesAsync();
            playout1Id = p1.Id;
            playout2Id = p2.Id;

            // Item de Playout 1 (iria até 18:10)
            await db.PlayoutItems.AddAsync(new PlayoutItem
            {
                PlayoutId = playout1Id,
                MediaItemId = _movie1.Id,
                Start = day.AddHours(17).UtcDateTime,
                Finish = day.AddHours(18).AddMinutes(10).UtcDateTime,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromMinutes(70)
            });

            // Item de Playout 2 (18:00 às 19:30)
            await db.PlayoutItems.AddAsync(new PlayoutItem
            {
                PlayoutId = playout2Id,
                MediaItemId = _movie2.Id,
                Start = day.AddHours(18).UtcDateTime,
                Finish = day.AddHours(19).AddMinutes(30).UtcDateTime,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromMinutes(90)
            });

            await db.SaveChangesAsync();
        }

        var handler = CreateHandler();

        // 1. Antes das 18:00 (17:55): canal transmite Playout 1 (Movie 1) limitado a 18:00
        var requestBefore = BuildRequest("30.1", day.AddHours(17).AddMinutes(55), hlsRealtime: true);
        Either<BaseError, PlayoutItemProcessModel> resultBefore = await handler.Handle(requestBefore, CancellationToken.None);
        resultBefore.IsRight.ShouldBeTrue();
        ((PlayoutItemProcessModel)resultBefore).Until.ToUniversalTime().ShouldBe(transitionTime.ToUniversalTime());

        // 2. No instante exato de transição (18:00), quando Until do item anterior é atingido no HLS:
        var requestTransition = BuildRequest("30.1", transitionTime, hlsRealtime: true);
        Either<BaseError, PlayoutItemProcessModel> resultTransition = await handler.Handle(requestTransition, CancellationToken.None);
        resultTransition.IsRight.ShouldBeTrue();

        // Comprova que transitou imediatamente para o Playout 2 (Movie 2)
        await _ffmpegProcessService.Received().ForPlayoutItem(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<bool>(),
            Arg.Any<Channel>(),
            Arg.Is<MediaItemVideoVersion>(v => v.MediaItem.Id == _movie2.Id),
            Arg.Any<MediaItemAudioVersion>(),
            Arg.Is<string>(path => path == _tempVideoFile2),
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
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Streaming_After_WindowEnd_With_No_Next_Playout_Should_Transition_To_Fallback_Slate()
    {
        // Playout 1: 14:00 às 18:00 (CortarNoHorario), sem nenhum outro playout no canal
        // Às 18:00 (fim da janela), o canal deve transitar para o Fallback Slate
        DateTimeOffset day = new(2026, 11, 16, 0, 0, 0, TimeSpan.Zero);
        DateTimeOffset transitionTime = day.AddHours(18);

        int channelId;
        int playoutId;

        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var channel = new Channel(Guid.NewGuid())
            {
                Number = "40.1",
                Name = "Fallback Channel",
                FFmpegProfileId = _ffmpegProfileId,
                Mode = ChannelMode.Television,
                StreamingMode = StreamingMode.HttpLiveStreamingSegmenter,
                FallbackSlate = new ChannelFallbackSlate
                {
                    Mode = FallbackSlateMode.SingleMedia,
                    MediaItemId = _movie2.Id,
                    IsLoop = true
                }
            };
            await db.Channels.AddAsync(channel);
            await db.SaveChangesAsync();
            channelId = channel.Id;

            var playout = new Playout
            {
                ChannelId = channelId,
                IsEnabled = true,
                CalendarMode = PlayoutCalendarMode.DiasDaSemana,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                WindowEndBehavior = PlayoutWindowEndBehavior.CortarNoHorario,
                DailyStartTime = TimeSpan.FromHours(14),
                DailyEndTime = TimeSpan.FromHours(18),
                CalendarRules =
                [
                    new PlayoutCalendarRule
                    {
                        DaysOfWeek = CalendarDayOfWeek.All,
                        DailyStartTime = TimeSpan.FromHours(14),
                        DailyEndTime = TimeSpan.FromHours(18)
                    }
                ]
            };
            await db.Playouts.AddAsync(playout);
            await db.SaveChangesAsync();
            playoutId = playout.Id;

            await db.PlayoutItems.AddAsync(new PlayoutItem
            {
                PlayoutId = playoutId,
                MediaItemId = _movie1.Id,
                Start = day.AddHours(17).UtcDateTime,
                Finish = day.AddHours(18).AddMinutes(10).UtcDateTime,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromMinutes(70)
            });
            await db.SaveChangesAsync();
        }

        var handler = CreateHandler();

        // Às 18:00 (fim da janela):
        var requestTransition = BuildRequest("40.1", transitionTime, hlsRealtime: true);
        Either<BaseError, PlayoutItemProcessModel> resultTransition = await handler.Handle(requestTransition, CancellationToken.None);
        resultTransition.IsRight.ShouldBeTrue();

        // Comprova que transitou para o Fallback Slate (usando _movie2 que é o FallbackMediaItemId do canal)
        await _ffmpegProcessService.Received().ForPlayoutItem(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<bool>(),
            Arg.Any<Channel>(),
            Arg.Is<MediaItemVideoVersion>(v => v.MediaItem.Id == _movie2.Id),
            Arg.Any<MediaItemAudioVersion>(),
            Arg.Is<string>(path => path == _tempVideoFile2),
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
            Arg.Is<FillerKind>(k => k == FillerKind.Fallback),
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
    public async Task Streaming_RealExecution_With_FFmpeg_And_FFprobe_Should_Cut_At_90Seconds_And_Transition()
    {
        string ffmpegPath = @"C:\Program Files\DownloadHelper CoApp\ffmpeg.exe";
        string ffprobePath = @"C:\Program Files\DownloadHelper CoApp\ffprobe.exe";

        if (!File.Exists(ffmpegPath) || !File.Exists(ffprobePath))
        {
            Assert.Ignore("ffmpeg ou ffprobe não encontrados no caminho esperado.");
            return;
        }

        string hlsDir = Path.Combine(Path.GetTempPath(), "hmcast_t11_8_real_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(hlsDir);

        try
        {
            // 1. Gera vídeo de 5 minutos (300 segundos) para o item original
            await Cli.Wrap(ffmpegPath)
                .WithArguments(["-y", "-f", "lavfi", "-i", "testsrc=size=320x240:rate=25", "-f", "lavfi", "-i", "anullsrc=r=44100:cl=stereo", "-t", "300", "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "aac", "-f", "mp4", _tempVideoFile1])
                .ExecuteAsync();

            // 2. Gera vídeo de 30 segundos para o próximo item
            await Cli.Wrap(ffmpegPath)
                .WithArguments(["-y", "-f", "lavfi", "-i", "testsrc=size=320x240:rate=25", "-f", "lavfi", "-i", "anullsrc=r=44100:cl=stereo", "-t", "30", "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "aac", "-f", "mp4", _tempVideoFile2])
                .ExecuteAsync();

            DateTimeOffset day = new(2026, 11, 16, 0, 0, 0, TimeSpan.Zero);
            DateTimeOffset windowStart = day.AddHours(14);
            DateTimeOffset windowEnd = windowStart.AddSeconds(90); // Janela de 90 segundos!
            DateTimeOffset itemFinish = windowStart.AddMinutes(5); // Item original de 5 minutos

            int channelId;
            int playout1Id;
            int playout2Id;

            await using (TvContext db = _contextFactory.CreateDbContext())
            {
                var channel = new Channel(Guid.NewGuid())
                {
                    Number = "99.1",
                    Name = "Real Execution Channel",
                    FFmpegProfileId = _ffmpegProfileId,
                    Mode = ChannelMode.Television,
                    StreamingMode = StreamingMode.HttpLiveStreamingSegmenter
                };
                await db.Channels.AddAsync(channel);
                await db.SaveChangesAsync();
                channelId = channel.Id;

                // Playout 1: Janela de 90 segundos com CortarNoHorario
                var p1 = new Playout
                {
                    ChannelId = channelId,
                    IsEnabled = true,
                    CalendarMode = PlayoutCalendarMode.DiasDaSemana,
                    DeliveryMode = PlayoutDeliveryMode.Loop,
                    WindowEndBehavior = PlayoutWindowEndBehavior.CortarNoHorario,
                    DailyStartTime = TimeSpan.FromHours(14),
                    DailyEndTime = TimeSpan.FromHours(14).Add(TimeSpan.FromSeconds(90)),
                    CalendarRules =
                    [
                        new PlayoutCalendarRule
                        {
                            DaysOfWeek = CalendarDayOfWeek.All,
                            DailyStartTime = TimeSpan.FromHours(14),
                            DailyEndTime = TimeSpan.FromHours(14).Add(TimeSpan.FromSeconds(90))
                        }
                    ]
                };
                await db.Playouts.AddAsync(p1);

                // Playout 2: Janela iniciando às 14:01:30 (logo após Playout 1)
                var p2 = new Playout
                {
                    ChannelId = channelId,
                    IsEnabled = true,
                    CalendarMode = PlayoutCalendarMode.DiasDaSemana,
                    DeliveryMode = PlayoutDeliveryMode.Loop,
                    WindowEndBehavior = PlayoutWindowEndBehavior.CortarNoHorario,
                    DailyStartTime = TimeSpan.FromHours(14).Add(TimeSpan.FromSeconds(90)),
                    DailyEndTime = TimeSpan.FromHours(15),
                    CalendarRules =
                    [
                        new PlayoutCalendarRule
                        {
                            DaysOfWeek = CalendarDayOfWeek.All,
                            DailyStartTime = TimeSpan.FromHours(14).Add(TimeSpan.FromSeconds(90)),
                            DailyEndTime = TimeSpan.FromHours(15)
                        }
                    ]
                };
                await db.Playouts.AddAsync(p2);
                await db.SaveChangesAsync();
                playout1Id = p1.Id;
                playout2Id = p2.Id;

                // Item do Playout 1: 5 minutos de duração (14:00 às 14:05)
                await db.PlayoutItems.AddAsync(new PlayoutItem
                {
                    PlayoutId = playout1Id,
                    MediaItemId = _movie1.Id,
                    Start = windowStart.UtcDateTime,
                    Finish = itemFinish.UtcDateTime,
                    InPoint = TimeSpan.Zero,
                    OutPoint = TimeSpan.FromMinutes(5)
                });

                // Item do Playout 2: 30 segundos (14:01:30 às 14:02:00)
                await db.PlayoutItems.AddAsync(new PlayoutItem
                {
                    PlayoutId = playout2Id,
                    MediaItemId = _movie2.Id,
                    Start = windowEnd.UtcDateTime,
                    Finish = windowEnd.AddSeconds(30).UtcDateTime,
                    InPoint = TimeSpan.Zero,
                    OutPoint = TimeSpan.FromSeconds(30)
                });

                await db.SaveChangesAsync();
            }

            var handler = CreateHandler();

            // 3. Executa handler para Playout 1 no início da janela (Now = 14:00:00)
            var request1 = BuildRequest("99.1", windowStart, hlsRealtime: true);
            Either<BaseError, PlayoutItemProcessModel> result1 = await handler.Handle(request1, CancellationToken.None);
            result1.IsRight.ShouldBeTrue();
            PlayoutItemProcessModel processModel1 = (PlayoutItemProcessModel)result1;

            // Comprova que o Until retornado pelo handler foi limitado exatamente a 14:01:30 (90 segundos)
            processModel1.Until.ToUniversalTime().ShouldBe(windowEnd.ToUniversalTime());
            TimeSpan duration1 = processModel1.MaybeDuration.IfNone(TimeSpan.Zero);
            duration1.TotalSeconds.ShouldBe(90.0);

            // 4. Executa o FFmpeg real gerando os segmentos HLS com a duração limitada calculada pelo handler (90 segundos)
            string playlistPath = Path.Combine(hlsDir, "live.m3u8");
            string segmentTemplate = Path.Combine(hlsDir, "live_%03d.ts");
            await Cli.Wrap(ffmpegPath)
                .WithArguments([
                    "-y",
                    "-i", _tempVideoFile1,
                    "-t", duration1.TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "-c:v", "libx264",
                    "-preset", "ultrafast",
                    "-c:a", "aac",
                    "-f", "hls",
                    "-hls_time", "10",
                    "-hls_list_size", "0",
                    "-hls_segment_filename", segmentTemplate,
                    playlistPath
                ])
                .ExecuteAsync();

            File.Exists(playlistPath).ShouldBeTrue();
            string[] generatedSegments = Directory.GetFiles(hlsDir, "live_*.ts");
            generatedSegments.Length.ShouldBeGreaterThan(0);

            // 5. Mede a duração dos segmentos com ffprobe real
            var probeOutput = new System.Text.StringBuilder();
            await Cli.Wrap(ffprobePath)
                .WithArguments([
                    "-v", "error",
                    "-show_entries", "format=duration",
                    "-of", "default=noprint_wrappers=1:nokey=1",
                    playlistPath
                ])
                .WithStandardOutputPipe(PipeTarget.ToStringBuilder(probeOutput))
                .ExecuteAsync();

            double measuredDuration = double.Parse(probeOutput.ToString().Trim(), System.Globalization.CultureInfo.InvariantCulture);

            // A duração dos segmentos HLS gerados do item foi limitada a 90 segundos (com tolerância de um intervalo de chave)
            measuredDuration.ShouldBe(90.0, 1.0);
            TestContext.Out.WriteLine($"Duração total medida dos segmentos do item pelo ffprobe: {measuredDuration:F2}s (esperado: 90s, original: 300s)");

            // 6. Transição: quando Until é atingido no HLS (Now = 14:01:30), o canal transita para o Playout 2 (Movie 2)
            var requestTransition = BuildRequest("99.1", windowEnd, hlsRealtime: true);
            Either<BaseError, PlayoutItemProcessModel> resultTransition = await handler.Handle(requestTransition, CancellationToken.None);
            resultTransition.IsRight.ShouldBeTrue();

            // Comprova que o item resolvido é o do Playout 2 (_movie2.Id)
            await _ffmpegProcessService.Received().ForPlayoutItem(
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<bool>(),
                Arg.Any<Channel>(),
                Arg.Is<MediaItemVideoVersion>(v => v.MediaItem.Id == _movie2.Id),
                Arg.Any<MediaItemAudioVersion>(),
                Arg.Is<string>(path => path == _tempVideoFile2),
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
                Arg.Any<CancellationToken>());

            TestContext.Out.WriteLine($"Transição confirmada com sucesso: às {windowEnd:HH:mm:ss} o canal transicionou para o Playout 2 (Movie 2).");
        }
        finally
        {
            if (Directory.Exists(hlsDir))
            {
                try { Directory.Delete(hlsDir, true); } catch { }
            }
        }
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

    private static GetPlayoutItemProcessByChannelNumber BuildRequest(string channelNumber, DateTimeOffset now, bool hlsRealtime = false) =>
        new(
            channelNumber,
            StreamingMode.HttpLiveStreamingSegmenter,
            now,
            false,
            hlsRealtime,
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
