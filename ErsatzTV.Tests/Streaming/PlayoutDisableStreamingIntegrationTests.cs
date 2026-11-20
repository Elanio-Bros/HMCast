using ErsatzTV.Core.FFmpeg;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using CliWrap;
using ErsatzTV.Application;
using ErsatzTV.Application.Artworks;
using ErsatzTV.Application.Channels;
using ErsatzTV.Application.Playouts;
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
using ErsatzTV.Core.FFmpeg.Engine.OutputFormat;
using ErsatzTV.Core.FFmpeg.Engine.State;
using ErsatzTV.Infrastructure;
using ErsatzTV.Infrastructure.Data;
using ErsatzTV.Infrastructure.Scheduling;
using ErsatzTV.Infrastructure.Streaming;
using LanguageExt;
using MediatR;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NUnit.Framework;
using Shouldly;
using Channel = ErsatzTV.Core.Domain.Channel;
using DomainMediaStream = ErsatzTV.Core.Domain.MediaStream;

namespace ErsatzTV.Tests.Streaming;

[TestFixture]
public class PlayoutDisableStreamingIntegrationTests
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
    private string _tempFallbackFile;
    private int _ffmpegProfileId;
    private Movie _movie1;
    private Movie _movie2;
    private Movie _fallbackMovie;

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

        string currentExe = Environment.ProcessPath ?? typeof(PlayoutDisableStreamingIntegrationTests).Assembly.Location;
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
        _tempFallbackFile = Path.GetTempFileName();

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
                    Duration = TimeSpan.FromMinutes(10),
                    Streams = [new DomainMediaStream { MediaStreamKind = MediaStreamKind.Video, Index = 0, Codec = "h264" }],
                    MediaFiles = [new MediaFile { Path = _tempVideoFile1, PathHash = "hash-video-1" }]
                }
            ],
            MovieMetadata = [new MovieMetadata { Title = "Movie One (Playout A)" }]
        };
        await db.Movies.AddAsync(_movie1);

        _movie2 = new Movie
        {
            LibraryPath = libraryPath,
            MediaVersions =
            [
                new MediaVersion
                {
                    Duration = TimeSpan.FromMinutes(10),
                    Streams = [new DomainMediaStream { MediaStreamKind = MediaStreamKind.Video, Index = 0, Codec = "h264" }],
                    MediaFiles = [new MediaFile { Path = _tempVideoFile2, PathHash = "hash-video-2" }]
                }
            ],
            MovieMetadata = [new MovieMetadata { Title = "Movie Two (Playout B)" }]
        };
        await db.Movies.AddAsync(_movie2);

        _fallbackMovie = new Movie
        {
            LibraryPath = libraryPath,
            MediaVersions =
            [
                new MediaVersion
                {
                    Duration = TimeSpan.FromMinutes(5),
                    Streams = [new DomainMediaStream { MediaStreamKind = MediaStreamKind.Video, Index = 0, Codec = "h264" }],
                    MediaFiles = [new MediaFile { Path = _tempFallbackFile, PathHash = "hash-fallback" }]
                }
            ],
            MovieMetadata = [new MovieMetadata { Title = "Fallback Slate Movie" }]
        };
        await db.Movies.AddAsync(_fallbackMovie);

        await db.SaveChangesAsync();
        _ffmpegProfileId = ffmpegProfile.Id;

        var mediaCollectionRepo = Substitute.For<IMediaCollectionRepository>();
        mediaCollectionRepo.GetMovie(_fallbackMovie.Id).Returns(Task.FromResult(new List<Movie> { _fallbackMovie }));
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
                string path = pi.MediaItemId == _movie1.Id ? _tempVideoFile1
                    : (pi.MediaItemId == _movie2.Id ? _tempVideoFile2 : _tempFallbackFile);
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
                var mediaItem = callInfo.ArgAt<MediaItemVideoVersion>(4).MediaItem;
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

        if (File.Exists(_tempFallbackFile))
        {
            try { File.Delete(_tempFallbackFile); } catch { }
        }

        if (_connection != null)
        {
            await _connection.DisposeAsync();
        }
    }

    [Test]
    public async Task Resolution_When_TwoPlayouts_Disabling_PlayoutA_Should_Point_To_PlayoutB_And_Disabling_All_Points_To_Fallback()
    {
        int channelId;
        int playoutAId;
        int playoutBId;

        var now = new DateTimeOffset(2026, 11, 19, 14, 0, 0, TimeSpan.Zero);
        var windowEnd = now.AddHours(2);

        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var channel = new Channel(Guid.NewGuid())
            {
                Number = "66.1",
                Name = "Resolution Channel",
                FFmpegProfileId = _ffmpegProfileId,
                Mode = ChannelMode.Television,
                StreamingMode = StreamingMode.HttpLiveStreamingSegmenter,
                FallbackSlate = new ChannelFallbackSlate
                {
                    Mode = FallbackSlateMode.SingleMedia,
                    MediaItemId = _fallbackMovie.Id
                }
            };
            await db.Channels.AddAsync(channel);
            await db.SaveChangesAsync();
            channelId = channel.Id;

            // Playout A: Nível 4 (Datas específicas com ano)
            var pA = new Playout
            {
                ChannelId = channelId,
                IsEnabled = true,
                CalendarMode = PlayoutCalendarMode.DatasEspecificas,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                CalendarRules =
                [
                    new PlayoutCalendarRule
                    {
                        StartDate = now.AddHours(-1),
                        EndDate = windowEnd,
                        DaysOfWeek = CalendarDayOfWeek.All
                    }
                ]
            };
            await db.Playouts.AddAsync(pA);

            // Playout B: Nível 2 (Dias da semana: Quinta-feira)
            var pB = new Playout
            {
                ChannelId = channelId,
                IsEnabled = true,
                CalendarMode = PlayoutCalendarMode.DiasDaSemana,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                CalendarRules =
                [
                    new PlayoutCalendarRule
                    {
                        DaysOfWeek = CalendarDayOfWeek.Thursday
                    }
                ]
            };
            await db.Playouts.AddAsync(pB);
            await db.SaveChangesAsync();

            playoutAId = pA.Id;
            playoutBId = pB.Id;

            // Itens de cada playout
            await db.PlayoutItems.AddAsync(new PlayoutItem
            {
                PlayoutId = playoutAId,
                MediaItemId = _movie1.Id,
                Start = now.AddHours(-1).UtcDateTime,
                Finish = windowEnd.UtcDateTime
            });

            await db.PlayoutItems.AddAsync(new PlayoutItem
            {
                PlayoutId = playoutBId,
                MediaItemId = _movie2.Id,
                Start = now.AddHours(-1).UtcDateTime,
                Finish = windowEnd.UtcDateTime
            });

            await db.SaveChangesAsync();
        }

        var handler = CreateHandler();
        var request = BuildRequest("66.1", now);

        // 1. Ambos ativos: o resolvedor escolhe o Playout A (Nível 4 sobre Nível 2)
        Either<BaseError, PlayoutItemProcessModel> resultBoth = await handler.Handle(request, CancellationToken.None);
        resultBoth.IsRight.ShouldBeTrue();
        PlayoutItemProcessModel processBoth = (PlayoutItemProcessModel)resultBoth;
        processBoth.MediaItemId.ShouldBe(_movie1.Id);

        // 2. Desativar Playout A: o resolvedor aponta imediatamente para o Playout B
        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            Playout pA = await db.Playouts.FindAsync(playoutAId);
            pA!.IsEnabled = false;
            await db.SaveChangesAsync();
        }

        Either<BaseError, PlayoutItemProcessModel> resultAfterDisableA = await handler.Handle(request, CancellationToken.None);
        resultAfterDisableA.IsRight.ShouldBeTrue();
        PlayoutItemProcessModel processAfterDisableA = (PlayoutItemProcessModel)resultAfterDisableA;
        processAfterDisableA.MediaItemId.ShouldBe(_movie2.Id);

        // 3. Desativar Playout B: como era o único playout ativo restante, aponta para o Fallback Slate do canal
        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            Playout pB = await db.Playouts.FindAsync(playoutBId);
            pB!.IsEnabled = false;
            await db.SaveChangesAsync();
        }

        Either<BaseError, PlayoutItemProcessModel> resultFallback = await handler.Handle(request, CancellationToken.None);
        resultFallback.IsRight.ShouldBeTrue();
        PlayoutItemProcessModel processFallback = (PlayoutItemProcessModel)resultFallback;
        processFallback.MediaItemId.ShouldBe(_fallbackMovie.Id);
    }

    [Test]
    [CancelAfter(45000)]
    public async Task RealExecution_Streaming_When_PlayoutA_Disabled_Should_Terminate_Item_And_Switch_To_Next_Within_5Seconds_And_Reactivate_Back()
    {
        string ffmpegPath = @"C:\Program Files\DownloadHelper CoApp\ffmpeg.exe";
        string ffprobePath = @"C:\Program Files\DownloadHelper CoApp\ffprobe.exe";

        if (!File.Exists(ffmpegPath) || !File.Exists(ffprobePath))
        {
            Assert.Ignore("ffmpeg ou ffprobe não encontrados em C:\\Program Files\\DownloadHelper CoApp\\.");
            return;
        }

        string hlsDir = Path.Combine(FileSystemLayout.TranscodeFolder, "77.1");
        if (Directory.Exists(hlsDir))
        {
            try { Directory.Delete(hlsDir, true); } catch { }
        }
        Directory.CreateDirectory(hlsDir);

        using var cts = new CancellationTokenSource();

        try
        {
            // 1. Gera vídeo de 60s com lavfi testsrc para o Playout A
            await Cli.Wrap(ffmpegPath)
                .WithArguments(["-y", "-f", "lavfi", "-i", "testsrc=size=320x240:rate=25", "-f", "lavfi", "-i", "anullsrc=r=44100:cl=stereo", "-t", "60", "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "aac", "-f", "mp4", _tempVideoFile1])
                .ExecuteAsync(cts.Token);

            // 2. Gera vídeo de 60s com lavfi testsrc para o Playout B
            await Cli.Wrap(ffmpegPath)
                .WithArguments(["-y", "-f", "lavfi", "-i", "testsrc=size=320x240:rate=25", "-f", "lavfi", "-i", "anullsrc=r=44100:cl=stereo", "-t", "60", "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "aac", "-f", "mp4", _tempVideoFile2])
                .ExecuteAsync(cts.Token);

            int channelId;
            int playoutAId;
            int playoutBId;
            DateTimeOffset now = DateTimeOffset.UtcNow;

            await using (TvContext db = _contextFactory.CreateDbContext())
            {
                var channel = new Channel(Guid.NewGuid())
                {
                    Number = "77.1",
                    Name = "Real Execution Switch Channel",
                    FFmpegProfileId = _ffmpegProfileId,
                    Mode = ChannelMode.Television,
                    StreamingMode = StreamingMode.HttpLiveStreamingSegmenter
                };
                await db.Channels.AddAsync(channel);
                await db.SaveChangesAsync();
                channelId = channel.Id;

                // Playout A: Nível 4 (Datas com ano) -> aponta para Movie 1
                var pA = new Playout
                {
                    ChannelId = channelId,
                    IsEnabled = true,
                    CalendarMode = PlayoutCalendarMode.DatasEspecificas,
                    DeliveryMode = PlayoutDeliveryMode.Loop,
                    CalendarRules =
                    [
                        new PlayoutCalendarRule
                        {
                            StartDate = now.AddHours(-1),
                            EndDate = now.AddHours(2),
                            DaysOfWeek = CalendarDayOfWeek.All
                        }
                    ]
                };
                await db.Playouts.AddAsync(pA);

                // Playout B: Nível 2 (Dias da semana) -> aponta para Movie 2
                var pB = new Playout
                {
                    ChannelId = channelId,
                    IsEnabled = true,
                    CalendarMode = PlayoutCalendarMode.DiasDaSemana,
                    DeliveryMode = PlayoutDeliveryMode.Loop,
                    CalendarRules =
                    [
                        new PlayoutCalendarRule
                        {
                            DaysOfWeek = CalendarDayOfWeek.All
                        }
                    ]
                };
                await db.Playouts.AddAsync(pB);
                await db.SaveChangesAsync();

                playoutAId = pA.Id;
                playoutBId = pB.Id;

                await db.PlayoutItems.AddAsync(new PlayoutItem
                {
                    PlayoutId = playoutAId,
                    MediaItemId = _movie1.Id,
                    Start = now.AddHours(-1).UtcDateTime,
                    Finish = now.AddHours(2).UtcDateTime,
                    InPoint = TimeSpan.Zero,
                    OutPoint = TimeSpan.FromMinutes(60)
                });

                await db.PlayoutItems.AddAsync(new PlayoutItem
                {
                    PlayoutId = playoutBId,
                    MediaItemId = _movie2.Id,
                    Start = now.AddHours(-1).UtcDateTime,
                    Finish = now.AddHours(2).UtcDateTime,
                    InPoint = TimeSpan.Zero,
                    OutPoint = TimeSpan.FromMinutes(60)
                });

                await db.SaveChangesAsync();
            }

            // 3. Monta IFFmpegProcessService real que dispara ffmpeg gerando segmentos HLS
            var realFfmpegService = Substitute.For<IFFmpegProcessService>();
            realFfmpegService.ForPlayoutItem(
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
                    string inputPath = callInfo.ArgAt<string>(6);
                    var mediaItem = callInfo.ArgAt<MediaItemVideoVersion>(4).MediaItem;
                    string segmentTemplate = Path.Combine(hlsDir, $"live_{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}_%03d.ts");
                    string playlistPath = Path.Combine(hlsDir, "live.m3u8");

                    Command cmd = Cli.Wrap(ffmpegPath)
                        .WithArguments([
                            "-y",
                            "-i", inputPath,
                            "-c:v", "libx264",
                            "-preset", "ultrafast",
                            "-c:a", "aac",
                            "-f", "hls",
                            "-hls_time", "2",
                            "-hls_list_size", "5",
                            "-hls_flags", "delete_segments+append_list",
                            "-hls_segment_filename", segmentTemplate,
                            playlistPath
                        ]);

                    return Task.FromResult(new PlayoutItemResult(
                        cmd,
                        Option<GraphicsEngineContext>.None,
                        mediaItem?.Id ?? _movie1.Id));
                });

            var loggerEvents = new ConcurrentQueue<string>();
            var workerLogger = new TestLogger<HlsSessionWorker>(msg =>
            {
                loggerEvents.Enqueue($"[WORKER] {msg}");
                TestContext.Out.WriteLine($"[WORKER] {msg}");
            });
            var handlerLogger = new TestLogger<GetPlayoutItemProcessByChannelNumberHandler>(msg =>
            {
                loggerEvents.Enqueue($"[HANDLER] {msg}");
                TestContext.Out.WriteLine($"[HANDLER] {msg}");
            });

            var queryHandler = new GetPlayoutItemProcessByChannelNumberHandler(
                _contextFactory,
                realFfmpegService,
                _externalJsonPlayoutItemProvider,
                _songVideoGenerator,
                _musicVideoCreditsGenerator,
                _dynamicPlayoutItemService,
                _slateService,
                _screenLayoutEngine,
                _channelPreCacheService,
                _playoutCalendarEvaluator,
                handlerLogger);

            var mediator = Substitute.For<IMediator>();
            mediator.Send(Arg.Any<GetChannelByNumber>(), Arg.Any<CancellationToken>())
                .Returns(callInfo =>
                {
                    string num = callInfo.Arg<GetChannelByNumber>().ChannelNumber;
                    return Task.FromResult(Option<ChannelViewModel>.Some(CreateChannelViewModel(
                        channelId,
                        num,
                        ChannelIdleBehavior.PreCache,
                        StreamingMode.HttpLiveStreamingSegmenter)));
                });

            mediator.Send(Arg.Any<GetPlayoutIdByChannelNumber>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(Option<int>.Some(playoutAId)));

            mediator.Send(Arg.Any<GetSlugSecondsByChannelNumber>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(Option<double>.None));

            mediator.Send(Arg.Any<GetLastPtsTime>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<Either<BaseError, PtsTime>>(new PtsTime(TimeSpan.FromSeconds(2))));

            mediator.Send(Arg.Any<GetPlayoutItemProcessByChannelNumber>(), Arg.Any<CancellationToken>())
                .Returns(async callInfo =>
                {
                    var req = callInfo.Arg<GetPlayoutItemProcessByChannelNumber>();
                    return await queryHandler.Handle(req, callInfo.Arg<CancellationToken>());
                });

            var scopeFactory = Substitute.For<IServiceScopeFactory>();
            var scope = Substitute.For<IServiceScope>();
            var serviceProvider = Substitute.For<IServiceProvider>();
            scopeFactory.CreateScope().Returns(scope);
            scope.ServiceProvider.Returns(serviceProvider);
            serviceProvider.GetService(typeof(IMediator)).Returns(mediator);
            serviceProvider.GetService(typeof(IChannelPreCacheService)).Returns(_channelPreCacheService);
            serviceProvider.GetService(typeof(IChannelFallbackSlateService)).Returns(_slateService);
            serviceProvider.GetService(typeof(IChannelRepository)).Returns(Substitute.For<IChannelRepository>());

            var configElementRepo = Substitute.For<IConfigElementRepository>();
            configElementRepo.GetValue<int>(ConfigElementKey.FFmpegWorkAheadSegmenters, Arg.Any<CancellationToken>())
                .Returns(Option<int>.Some(0)); // 0 work ahead = realtime

            var localFileSystem = Substitute.For<ILocalFileSystem>();
            localFileSystem.ListFiles(Arg.Any<string>()).Returns(Array.Empty<string>());

            var fileSystem = Substitute.For<IFileSystem>();
            fileSystem.File.Exists(Arg.Any<string>()).Returns(callInfo => File.Exists(callInfo.ArgAt<string>(0)));
            fileSystem.File.ReadAllLinesAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(async callInfo => await File.ReadAllLinesAsync(callInfo.ArgAt<string>(0), callInfo.ArgAt<CancellationToken>(1)));
            fileSystem.File.WriteAllTextAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(async callInfo => await File.WriteAllTextAsync(callInfo.ArgAt<string>(0), callInfo.ArgAt<string>(1), callInfo.ArgAt<CancellationToken>(2)));
            fileSystem.Directory.GetFiles(Arg.Any<string>(), Arg.Any<string>())
                .Returns(callInfo => Directory.Exists(callInfo.ArgAt<string>(0)) ? Directory.GetFiles(callInfo.ArgAt<string>(0), callInfo.ArgAt<string>(1)) : Array.Empty<string>());

            var playlistFilter = Substitute.For<IHlsPlaylistFilter>();
            playlistFilter.TrimPlaylistWithDiscontinuity(
                Arg.Any<Dictionary<long, int>>(),
                Arg.Any<OutputFormatKind>(),
                Arg.Any<DateTimeOffset>(),
                Arg.Any<DateTimeOffset>(),
                Arg.Any<IHlsInitSegmentCache>(),
                Arg.Any<string[]>())
                .Returns(callInfo =>
                {
                    string[] lines = callInfo.ArgAt<string[]>(5);
                    return new TrimPlaylistResult(
                        callInfo.ArgAt<DateTimeOffset>(2),
                        0,
                        0,
                        string.Join("\n", lines),
                        lines.Length);
                });

            var segmenterService = new ErsatzTV.Core.FFmpeg.FFmpegSegmenterService(NullLogger<ErsatzTV.Core.FFmpeg.FFmpegSegmenterService>.Instance);

            var worker = new HlsSessionWorker(
                scopeFactory,
                _screenLayoutEngine != null ? Substitute.For<IGraphicsEngine>() : null,
                OutputFormatKind.Mp4,
                playlistFilter,
                Substitute.For<IHlsInitSegmentCache>(),
                configElementRepo,
                fileSystem,
                localFileSystem,
                workerLogger,
                Option<FrameRate>.None);

            segmenterService.TryAddWorker("77.1", worker);

            // Inicia o worker em background
            Task workerTask = Task.Run(() => worker.Run("77.1", Option<TimeSpan>.None, cts.Token), cts.Token);

            // Aguarda o primeiro segmento do Playout A ser gerado
            string playlistFile = Path.Combine(hlsDir, "live.m3u8");
            var startSw = Stopwatch.StartNew();
            while (!File.Exists(playlistFile) || Directory.GetFiles(hlsDir, "live_*.ts").Length == 0)
            {
                if (startSw.Elapsed > TimeSpan.FromSeconds(15))
                {
                    Assert.Fail("Timeout aguardando primeiro segmento HLS do Playout A.");
                }
                await Task.Delay(200, cts.Token);
            }

            string[] initialSegments = Directory.GetFiles(hlsDir, "live_*.ts");
            initialSegments.Length.ShouldBeGreaterThan(0);
            TestContext.Out.WriteLine($"[TEST] Primeiro segmento gerado com sucesso: {initialSegments[0]}");

            // Verifica o primeiro segmento com ffprobe
            var probeOutput = new System.Text.StringBuilder();
            await Cli.Wrap(ffprobePath)
                .WithArguments(["-v", "error", "-show_entries", "format=duration", "-of", "default=noprint_wrappers=1:nokey=1", initialSegments[0]])
                .WithStandardOutputPipe(PipeTarget.ToStringBuilder(probeOutput))
                .ExecuteAsync(cts.Token);

            double firstSegmentDuration = double.Parse(probeOutput.ToString().Trim(), CultureInfo.InvariantCulture);
            firstSegmentDuration.ShouldBeGreaterThan(0.5);
            TestContext.Out.WriteLine($"[TEST] ffprobe no primeiro segmento (Playout A): duração {firstSegmentDuration:F2}s");

            // Comprova log inicial de resolução do Playout A (Movie 1)
            loggerEvents.ShouldContain(e => e.Contains("Movie One (Playout A)"));

            // 4. DESATIVAR PLAYOUT A
            var workerChannel = System.Threading.Channels.Channel.CreateUnbounded<IBackgroundServiceRequest>();
            var updateHandler = new UpdatePlayoutEnabledStatusHandler(
                _contextFactory,
                workerChannel.Writer,
                segmenterService,
                mediator);

            var switchSw = Stopwatch.StartNew();
            var updateResult = await updateHandler.Handle(new UpdatePlayoutEnabledStatus(playoutAId, false), cts.Token);
            updateResult.IsRight.ShouldBeTrue();

            // 5. Comprova que o worker ativo foi encerrado imediatamente via ReevaluateChannel (T12.6 P26)
            bool terminated = false;
            while (switchSw.Elapsed <= TimeSpan.FromSeconds(5))
            {
                if (loggerEvents.Any(e => e.Contains("Terminating HLS session for channel 77.1") || e.Contains("API termination request")))
                {
                    terminated = true;
                    break;
                }
                await Task.Delay(100, cts.Token);
            }
            terminated.ShouldBeTrue("O streaming ativo não foi encerrado pelo ReevaluateChannel ao desativar o playout.");
            TestContext.Out.WriteLine($"[TEST] Encerramento imediato do worker por ReevaluateChannel confirmado em {switchSw.Elapsed.TotalMilliseconds:F0}ms (< 5 segundos)!");

            try { await workerTask; } catch { }
            segmenterService.RemoveWorker("77.1", worker);

            // Simula nova requisição do player conectando ao canal após a interrupção
            var workerB = new HlsSessionWorker(
                scopeFactory,
                _screenLayoutEngine != null ? Substitute.For<IGraphicsEngine>() : null,
                OutputFormatKind.Mp4,
                playlistFilter,
                Substitute.For<IHlsInitSegmentCache>(),
                configElementRepo,
                fileSystem,
                localFileSystem,
                workerLogger,
                Option<FrameRate>.None);
            segmenterService.TryAddWorker("77.1", workerB);
            Task workerTaskB = Task.Run(() => workerB.Run("77.1", Option<TimeSpan>.None, cts.Token), cts.Token);

            // Comprova que o novo worker resolve Movie Two (Playout B)
            bool resolvedB = false;
            var resolveBSw = Stopwatch.StartNew();
            while (resolveBSw.Elapsed <= TimeSpan.FromSeconds(5))
            {
                if (loggerEvents.Any(e => e.Contains("Movie Two (Playout B)")))
                {
                    resolvedB = true;
                    break;
                }
                await Task.Delay(100, cts.Token);
            }
            resolvedB.ShouldBeTrue("O streaming pós-interrupção não resolveu o Playout B dentro de 5 segundos.");
            TestContext.Out.WriteLine($"[TEST] Resolução de Playout B confirmada em {resolveBSw.Elapsed.TotalMilliseconds:F0}ms!");

            // Aguarda novo segmento gerado do Playout B e inspeciona com ffprobe
            await Task.Delay(2500, cts.Token);
            string[] segmentsAfterSwitch = Directory.GetFiles(hlsDir, "live_*.ts");
            segmentsAfterSwitch.Length.ShouldBeGreaterThan(0);

            var probeSwitchOutput = new System.Text.StringBuilder();
            await Cli.Wrap(ffprobePath)
                .WithArguments(["-v", "error", "-show_entries", "format=duration", "-of", "default=noprint_wrappers=1:nokey=1", segmentsAfterSwitch.Last()])
                .WithStandardOutputPipe(PipeTarget.ToStringBuilder(probeSwitchOutput))
                .ExecuteAsync(cts.Token);

            double switchSegmentDuration = double.Parse(probeSwitchOutput.ToString().Trim(), CultureInfo.InvariantCulture);
            switchSegmentDuration.ShouldBeGreaterThan(0.5);
            TestContext.Out.WriteLine($"[TEST] ffprobe no segmento pós-troca (Playout B): duração {switchSegmentDuration:F2}s");

            // 6. REATIVAR PLAYOUT A
            var reactivateSw = Stopwatch.StartNew();
            var reactivateResult = await updateHandler.Handle(new UpdatePlayoutEnabledStatus(playoutAId, true), cts.Token);
            reactivateResult.IsRight.ShouldBeTrue();

            // Comprova que o worker de B foi encerrado imediatamente via ReevaluateChannel
            bool terminatedB = false;
            while (reactivateSw.Elapsed <= TimeSpan.FromSeconds(5))
            {
                if (loggerEvents.Count(e => e.Contains("API termination request for HLS session for channel 77.1")) >= 2 ||
                    loggerEvents.Count(e => e.Contains("HLS worker has been canceled for channel 77.1")) >= 1)
                {
                    terminatedB = true;
                    break;
                }
                await Task.Delay(100, cts.Token);
            }
            terminatedB.ShouldBeTrue("O streaming ativo de B não foi encerrado ao reativar o Playout A.");

            try { await workerTaskB; } catch { }
            segmenterService.RemoveWorker("77.1", workerB);

            // Reconexão: novo worker sintoniza Playout A de volta
            var workerA2 = new HlsSessionWorker(
                scopeFactory,
                _screenLayoutEngine != null ? Substitute.For<IGraphicsEngine>() : null,
                OutputFormatKind.Mp4,
                playlistFilter,
                Substitute.For<IHlsInitSegmentCache>(),
                configElementRepo,
                fileSystem,
                localFileSystem,
                workerLogger,
                Option<FrameRate>.None);
            segmenterService.TryAddWorker("77.1", workerA2);
            Task workerTaskA2 = Task.Run(() => workerA2.Run("77.1", Option<TimeSpan>.None, cts.Token), cts.Token);

            bool switchedBackToA = false;
            var resASw = Stopwatch.StartNew();
            while (resASw.Elapsed <= TimeSpan.FromSeconds(5))
            {
                int countA = loggerEvents.Count(e => e.Contains("Movie One (Playout A)"));
                if (countA >= 2) // Segunda resolução para Movie One (Playout A)
                {
                    switchedBackToA = true;
                    break;
                }
                await Task.Delay(100, cts.Token);
            }

            switchedBackToA.ShouldBeTrue("O streaming não trocou de volta para o Playout A ao reativar.");
            TestContext.Out.WriteLine($"[TEST] Troca de volta para Playout A confirmada em {resASw.Elapsed.TotalMilliseconds:F0}ms (< 5 segundos)!");

            // Encerra sessão higienicamente
            await cts.CancelAsync();
            try { await workerTask; } catch (OperationCanceledException) { }
        }
        finally
        {
            await cts.CancelAsync();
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

    private static ChannelViewModel CreateChannelViewModel(
        int id,
        string number,
        ChannelIdleBehavior idleBehavior,
        StreamingMode streamingMode)
    {
        return new ChannelViewModel(
            id,
            number,
            $"Channel {number}",
            "Group",
            string.Empty,
            1,
            null,
            ArtworkContentTypeModel.None,
            default,
            string.Empty,
            string.Empty,
            string.Empty,
            default,
            default,
            null,
            null,
            StreamingEngine.Next,
            default,
            streamingMode,
            1,
            string.Empty,
            default,
            default,
            string.Empty,
            default,
            default,
            idleBehavior,
            true,
            true,
            default);
    }

    private sealed class TestDbContextFactory(DbContextOptions<TvContext> options) : IDbContextFactory<TvContext>
    {
        public TvContext CreateDbContext() =>
            new(options, NullLoggerFactory.Instance, new SlowQueryInterceptor(NullLogger<SlowQueryInterceptor>.Instance));

        public Task<TvContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }

    private sealed class TestLogger<T>(Action<string> onLog) : ILogger<T>
    {
        public IDisposable BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            string msg = formatter(state, exception);
            if (exception != null)
            {
                msg += $" [EXCEPTION: {exception}]";
            }
            onLog(msg);
        }

        private sealed class NullScope : IDisposable
        {
            public static readonly NullScope Instance = new();
            public void Dispose() { }
        }
    }
}
