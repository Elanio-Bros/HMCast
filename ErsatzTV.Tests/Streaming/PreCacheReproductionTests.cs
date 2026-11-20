using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using CliWrap;
using ErsatzTV.Application.Channels;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Application.Streaming;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Filler;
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
using ErsatzTV.Infrastructure.Data.Repositories;
using ErsatzTV.Infrastructure.Scheduling;
using LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NUnit.Framework;
using Shouldly;
using DomainMediaStream = ErsatzTV.Core.Domain.MediaStream;
using ErsatzTV.Core.FFmpeg;

namespace ErsatzTV.Tests.Streaming;

[TestFixture]
public class PreCacheReproductionTests
{
    private SqliteConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private ChannelFallbackSlateService _slateService;
    private IPlayoutCalendarEvaluator _playoutCalendarEvaluator;
    private IFFmpegProcessService _ffmpegProcessService;
    private IExternalJsonPlayoutItemProvider _externalJsonPlayoutItemProvider;
    private ISongVideoGenerator _songVideoGenerator;
    private IMusicVideoCreditsGenerator _musicVideoCreditsGenerator;
    private IDynamicPlayoutItemService _dynamicPlayoutItemService;
    private IScreenLayoutEngine _screenLayoutEngine;
    private List<string> _handlerLogs;
    private List<string> _preCacheLogs;
    private string _tempVideoFile0;
    private string _tempVideoFile1;
    private string _tempVideoFile2;
    private string _tempVideoFile3;
    private Movie _movie0;
    private Movie _movie1;
    private Movie _movie2;
    private Movie _movie3;
    private int _ffmpegProfileId;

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

        string currentExe = Environment.ProcessPath ?? typeof(PreCacheReproductionTests).Assembly.Location;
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

        _tempVideoFile0 = Path.GetTempFileName();
        _tempVideoFile1 = Path.GetTempFileName();
        _tempVideoFile2 = Path.GetTempFileName();
        _tempVideoFile3 = Path.GetTempFileName();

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

        _movie0 = new Movie
        {
            LibraryPath = libraryPath,
            MediaVersions =
            [
                new MediaVersion
                {
                    Duration = TimeSpan.FromSeconds(90),
                    Streams = [new DomainMediaStream { MediaStreamKind = MediaStreamKind.Video, Index = 0, Codec = "h264" }],
                    MediaFiles = [new MediaFile { Path = _tempVideoFile0, PathHash = "hash-video-0" }]
                }
            ],
            MovieMetadata = [new MovieMetadata { Title = "Item 0 de 3h atrás (Passado Remoto)" }]
        };
        _movie1 = new Movie
        {
            LibraryPath = libraryPath,
            MediaVersions =
            [
                new MediaVersion
                {
                    Duration = TimeSpan.FromSeconds(90),
                    Streams = [new DomainMediaStream { MediaStreamKind = MediaStreamKind.Video, Index = 0, Codec = "h264" }],
                    MediaFiles = [new MediaFile { Path = _tempVideoFile1, PathHash = "hash-video-1" }]
                }
            ],
            MovieMetadata = [new MovieMetadata { Title = "Item 1 Passado" }]
        };
        _movie2 = new Movie
        {
            LibraryPath = libraryPath,
            MediaVersions =
            [
                new MediaVersion
                {
                    Duration = TimeSpan.FromSeconds(90),
                    Streams = [new DomainMediaStream { MediaStreamKind = MediaStreamKind.Video, Index = 0, Codec = "h264" }],
                    MediaFiles = [new MediaFile { Path = _tempVideoFile2, PathHash = "hash-video-2" }]
                }
            ],
            MovieMetadata = [new MovieMetadata { Title = "Item 2 Atual" }]
        };
        _movie3 = new Movie
        {
            LibraryPath = libraryPath,
            MediaVersions =
            [
                new MediaVersion
                {
                    Duration = TimeSpan.FromSeconds(90),
                    Streams = [new DomainMediaStream { MediaStreamKind = MediaStreamKind.Video, Index = 0, Codec = "h264" }],
                    MediaFiles = [new MediaFile { Path = _tempVideoFile3, PathHash = "hash-video-3" }]
                }
            ],
            MovieMetadata = [new MovieMetadata { Title = "Item 3 Futuro" }]
        };

        await db.Movies.AddRangeAsync(_movie0, _movie1, _movie2, _movie3);
        await db.SaveChangesAsync();

        _ffmpegProfileId = ffmpegProfile.Id;

        _playoutCalendarEvaluator = new PlayoutCalendarEvaluator();

        var mediaCollectionRepo = Substitute.For<IMediaCollectionRepository>();
        mediaCollectionRepo.GetMovie(Arg.Any<int>()).Returns(Task.FromResult(new List<Movie> { _movie1 }));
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
                string path = pi.MediaItemId == _movie0.Id ? _tempVideoFile0
                    : (pi.MediaItemId == _movie1.Id ? _tempVideoFile1
                    : (pi.MediaItemId == _movie2.Id ? _tempVideoFile2 : _tempVideoFile3));
                return Task.FromResult<Either<BaseError, PlayoutItemWithPath>>(new PlayoutItemWithPath(pi, path));
            });

        _screenLayoutEngine = Substitute.For<IScreenLayoutEngine>();
        _handlerLogs = [];
        _preCacheLogs = [];

        _ffmpegProcessService = Substitute.For<IFFmpegProcessService>();
        _ffmpegProcessService.ForPlayoutItem(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<Channel>(),
                Arg.Any<MediaItemVideoVersion>(), Arg.Any<MediaItemAudioVersion>(),
                Arg.Any<string>(), Arg.Any<string>(),
                Arg.Any<Func<FFmpegPlaybackSettings, Task<List<Subtitle>>>>(),
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<ChannelSubtitleMode>(),
                Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(),
                Arg.Any<TimeSpan>(), Arg.Any<List<PlayoutItemGraphicsElement>>(),
                Arg.Any<string>(), Arg.Any<VaapiDriver>(), Arg.Any<string>(), Arg.Any<Option<int>>(),
                Arg.Any<bool>(), Arg.Any<StreamInputKind>(), Arg.Any<FillerKind>(),
                Arg.Any<TimeSpan>(), Arg.Any<DateTimeOffset>(),
                Arg.Any<IList<Tuple<TimeSpan, TimeSpan>>>(), Arg.Any<TimeSpan>(),
                Arg.Any<Option<FrameRate>>(), Arg.Any<Option<string>>(),
                Arg.Any<Action<FFmpegPipeline>>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                var mediaItem = callInfo.ArgAt<MediaItemVideoVersion>(4).MediaItem;
                DateTimeOffset nowArg = callInfo.ArgAt<DateTimeOffset>(15);
                DateTimeOffset startArg = callInfo.ArgAt<DateTimeOffset>(13);
                TimeSpan seek = nowArg - startArg;
                return Task.FromResult(new PlayoutItemResult(
                    Cli.Wrap("cmd").WithArguments(["/c", "echo", $"seek={seek.TotalSeconds}"]),
                    Option<GraphicsEngineContext>.None,
                    mediaItem?.Id ?? 0));
            });
    }

    [TearDown]
    public async Task TearDown()
    {
        try { if (File.Exists(_tempVideoFile0)) File.Delete(_tempVideoFile0); } catch { }
        try { if (File.Exists(_tempVideoFile1)) File.Delete(_tempVideoFile1); } catch { }
        try { if (File.Exists(_tempVideoFile2)) File.Delete(_tempVideoFile2); } catch { }
        try { if (File.Exists(_tempVideoFile3)) File.Delete(_tempVideoFile3); } catch { }
        if (_connection != null)
        {
            await _connection.DisposeAsync();
        }
    }

    [Test]
    public async Task Passo1_Reproduzir_PreCache_Ligar_Servidor_Meio_Item2()
    {
        // Instante atual do servidor: agora real (UTC)
        DateTimeOffset now = DateTimeOffset.UtcNow;
        TimeSpan localOffset = TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow);

        // Itens de 90s:
        // Item 0: De 3 horas atrás (horário UTC = now + offsetLocal - 45s a now + offsetLocal + 45s)
        // Como offsetLocal é -03:00:00, now + offsetLocal subtrai 3 horas de now!
        DateTimeOffset item0Start = now + localOffset - TimeSpan.FromSeconds(45);
        DateTimeOffset item0Finish = item0Start.AddSeconds(90);

        // Item 1: 90s anterior ao atual (now - 135s a now - 45s)
        DateTimeOffset item1Start = now.AddSeconds(-135);
        DateTimeOffset item1Finish = now.AddSeconds(-45);

        // Item 2: NO AR AGORA (now - 45s a now + 45s). Servidor ligando no meio dele (seek 45s).
        DateTimeOffset item2Start = now.AddSeconds(-45);
        DateTimeOffset item2Finish = now.AddSeconds(45);

        // Item 3: Futuro (now + 45s a now + 135s)
        DateTimeOffset item3Start = now.AddSeconds(45);
        DateTimeOffset item3Finish = now.AddSeconds(135);

        int channelId;
        const string channelNumber = "99.2";

        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var channel = new Channel(Guid.NewGuid())
            {
                Number = channelNumber,
                Name = "Canal PreCache Reproducao",
                FFmpegProfileId = _ffmpegProfileId,
                Mode = ChannelMode.Television,
                StreamingMode = StreamingMode.HttpLiveStreamingSegmenter,
                IdleBehavior = ChannelIdleBehavior.PreCache
            };
            await db.Channels.AddAsync(channel);
            await db.SaveChangesAsync();
            channelId = channel.Id;

            var playout = new Playout
            {
                ChannelId = channelId,
                IsEnabled = true,
                ScheduleKind = PlayoutScheduleKind.Classic,
                Items = new List<PlayoutItem>
                {
                    new()
                    {
                        MediaItemId = _movie0.Id,
                        Start = item0Start.UtcDateTime,
                        Finish = item0Finish.UtcDateTime
                    },
                    new()
                    {
                        MediaItemId = _movie1.Id,
                        Start = item1Start.UtcDateTime,
                        Finish = item1Finish.UtcDateTime
                    },
                    new()
                    {
                        MediaItemId = _movie2.Id,
                        Start = item2Start.UtcDateTime,
                        Finish = item2Finish.UtcDateTime
                    },
                    new()
                    {
                        MediaItemId = _movie3.Id,
                        Start = item3Start.UtcDateTime,
                        Finish = item3Finish.UtcDateTime
                    }
                }
            };
            await db.Playouts.AddAsync(playout);
            await db.SaveChangesAsync();
        }

        TestContext.Out.WriteLine("================ REPRODUÇÃO PASSO 1 ================");
        TestContext.Out.WriteLine($"Instante atual: {now:O}");
        TestContext.Out.WriteLine($"Local TimeZone do servidor: {TimeZoneInfo.Local.DisplayName} (Offset: {localOffset})");
        TestContext.Out.WriteLine($"Item 0 (3h atrás): {item0Start:O} até {item0Finish:O} (Título: {_movie0.MovieMetadata.Head().Title})");
        TestContext.Out.WriteLine($"Item 1 (Passado imediato): {item1Start:O} até {item1Finish:O} (Título: {_movie1.MovieMetadata.Head().Title})");
        TestContext.Out.WriteLine($"Item 2 (DEVERIA TOCAR): {item2Start:O} até {item2Finish:O} (Título: {_movie2.MovieMetadata.Head().Title}, Deslocamento esperado: 45s)");
        TestContext.Out.WriteLine($"Item 3 (Futuro): {item3Start:O} até {item3Finish:O} (Título: {_movie3.MovieMetadata.Head().Title})");

        // Montamos o ChannelPreCacheService
        var services = new ServiceCollection();
        services.AddSingleton<IDbContextFactory<TvContext>>(_contextFactory);
        services.AddScoped<IChannelRepository, ChannelRepository>();
        services.AddScoped<IPlayoutCalendarEvaluator>(_ => _playoutCalendarEvaluator);
        var serviceProvider = services.BuildServiceProvider();
        var scopeFactory = serviceProvider.GetRequiredService<IServiceScopeFactory>();

        var preCacheLogger = new TestLogger<ChannelPreCacheService>(msg => _preCacheLogs.Add(msg));
        var handlerLogger = new TestLogger<GetPlayoutItemProcessByChannelNumberHandler>(msg => _handlerLogs.Add(msg));

        var preCacheService = new ChannelPreCacheService(scopeFactory, preCacheLogger);

        // PASSO 1: Ao ligar o servidor no meio do item 2, roda WarmupChannel:
        await preCacheService.WarmupChannel(channelNumber, CancellationToken.None);

        Option<PreCachedChannelSession> preCached = preCacheService.GetPreCachedSession(channelNumber);
        TestContext.Out.WriteLine($"[Pré-cache após Warmup no meio do item 2]");
        TestContext.Out.WriteLine($"Sessão foi criada? {preCached.IsSome}");
        if (preCached.IsSome)
        {
            var session = (PreCachedChannelSession)preCached;
            TestContext.Out.WriteLine($"Item escolhido pelo PreCache: MediaItemId={session.CurrentItem.MediaItemId}");
            TestContext.Out.WriteLine($"Início do item escolhido: {session.CurrentItem.Start} (Kind: {session.CurrentItem.Start.Kind})");
            TestContext.Out.WriteLine($"Fim do item escolhido: {session.CurrentItem.Finish} (Kind: {session.CurrentItem.Finish.Kind})");
            TestContext.Out.WriteLine($"session.ItemFinish (DateTimeOffset): {session.ItemFinish:O} (Offset: {session.ItemFinish.Offset})");
            TestContext.Out.WriteLine($"CurrentSeek do PreCache: {session.CurrentSeek}");
        }

        // Agora requisitamos o canal via Handler de streaming:
        var handler = new GetPlayoutItemProcessByChannelNumberHandler(
            _contextFactory,
            _ffmpegProcessService,
            _externalJsonPlayoutItemProvider,
            _songVideoGenerator,
            _musicVideoCreditsGenerator,
            _dynamicPlayoutItemService,
            _slateService,
            _screenLayoutEngine,
            preCacheService,
            _playoutCalendarEvaluator,
            handlerLogger);

        var request = new GetPlayoutItemProcessByChannelNumber(
            channelNumber,
            StreamingMode.HttpLiveStreamingSegmenter,
            now,
            false,
            true,
            DateTimeOffset.Now,
            TimeSpan.Zero,
            Option<FrameRate>.None,
            false,
            Option<int>.None);

        Either<BaseError, PlayoutItemProcessModel> result = await handler.Handle(request, CancellationToken.None);
        result.IsRight.ShouldBeTrue();
        PlayoutItemProcessModel processModel = (PlayoutItemProcessModel)result;

        TestContext.Out.WriteLine($"[Resultado da Sintonia]");
        TestContext.Out.WriteLine($"MediaItemId escolhido: {processModel.MediaItemId} (Deveria ser {_movie2.Id} / {_movie2.MovieMetadata.Head().Title})");
        TestContext.Out.WriteLine($"Escolheu o Item 0 (de 3h atrás)? {processModel.MediaItemId == _movie0.Id}");

        TestContext.Out.WriteLine("Logs capturados:");
        foreach (var log in _preCacheLogs)
        {
            TestContext.Out.WriteLine($"[PreCache Log] {log}");
        }
        foreach (var log in _handlerLogs)
        {
            TestContext.Out.WriteLine($"[Handler Log] {log}");
        }
        TestContext.Out.WriteLine("=====================================================");

        // Comprovação: o pré-cache e o handler escolhem o Item 2 (Item Atual, cobrindo o instante 'now')
        processModel.MediaItemId.ShouldBe(_movie2.Id, "Comprovação da correção: ao ligar o servidor no meio do item 2, o canal deve tocar o Item 2 e nunca o Item 0!");
        processModel.MediaItemId.ShouldNotBe(_movie0.Id);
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
            onLog(formatter(state, exception));
        }

        private sealed class NullScope : IDisposable
        {
            public static readonly NullScope Instance = new();
            public void Dispose() { }
        }
    }
}
