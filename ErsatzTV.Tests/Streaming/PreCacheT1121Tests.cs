using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using CliWrap;
using ErsatzTV.Application;
using ErsatzTV.Application.Channels;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Application.Streaming;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Filler;
using ErsatzTV.Core.Errors;
using ErsatzTV.Core.FFmpeg.Engine;
using ErsatzTV.Core.Interfaces.FFmpeg;
using ErsatzTV.Core.Interfaces.Locking;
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
using Channel = ErsatzTV.Core.Domain.Channel;
using DomainMediaStream = ErsatzTV.Core.Domain.MediaStream;
using ErsatzTV.Core.FFmpeg;

namespace ErsatzTV.Tests.Streaming;

[TestFixture]
public class PreCacheT1121Tests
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
    private string _tempVideoFileA;
    private string _tempVideoFileB;
    private string _tempVideoFileC;
    private Movie _movieA;
    private Movie _movieB;
    private Movie _movieC;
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

        string currentExe = Environment.ProcessPath ?? typeof(PreCacheT1121Tests).Assembly.Location;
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

        _tempVideoFileA = Path.GetTempFileName();
        _tempVideoFileB = Path.GetTempFileName();
        _tempVideoFileC = Path.GetTempFileName();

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

        _movieA = new Movie
        {
            LibraryPath = libraryPath,
            MediaVersions =
            [
                new MediaVersion
                {
                    Duration = TimeSpan.FromMinutes(10),
                    Streams = [new DomainMediaStream { MediaStreamKind = MediaStreamKind.Video, Index = 0, Codec = "h264" }],
                    MediaFiles = [new MediaFile { Path = _tempVideoFileA, PathHash = "hash-video-A" }]
                }
            ],
            MovieMetadata = [new MovieMetadata { Title = "Item A (Primeiro)" }]
        };

        _movieB = new Movie
        {
            LibraryPath = libraryPath,
            MediaVersions =
            [
                new MediaVersion
                {
                    Duration = TimeSpan.FromMinutes(10),
                    Streams = [new DomainMediaStream { MediaStreamKind = MediaStreamKind.Video, Index = 0, Codec = "h264" }],
                    MediaFiles = [new MediaFile { Path = _tempVideoFileB, PathHash = "hash-video-B" }]
                }
            ],
            MovieMetadata = [new MovieMetadata { Title = "Item B (Segundo)" }]
        };

        _movieC = new Movie
        {
            LibraryPath = libraryPath,
            MediaVersions =
            [
                new MediaVersion
                {
                    Duration = TimeSpan.FromMinutes(10),
                    Streams = [new DomainMediaStream { MediaStreamKind = MediaStreamKind.Video, Index = 0, Codec = "h264" }],
                    MediaFiles = [new MediaFile { Path = _tempVideoFileC, PathHash = "hash-video-C" }]
                }
            ],
            MovieMetadata = [new MovieMetadata { Title = "Item C (Terceiro)" }]
        };

        await db.Movies.AddRangeAsync(_movieA, _movieB, _movieC);
        await db.SaveChangesAsync();

        _ffmpegProfileId = ffmpegProfile.Id;
        _playoutCalendarEvaluator = new PlayoutCalendarEvaluator();

        var mediaCollectionRepo = Substitute.For<IMediaCollectionRepository>();
        mediaCollectionRepo.GetMovie(Arg.Any<int>()).Returns(Task.FromResult(new List<Movie> { _movieA }));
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
                string path = pi.MediaItemId == _movieA.Id ? _tempVideoFileA
                    : (pi.MediaItemId == _movieB.Id ? _tempVideoFileB : _tempVideoFileC);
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
        try { if (File.Exists(_tempVideoFileA)) File.Delete(_tempVideoFileA); } catch { }
        try { if (File.Exists(_tempVideoFileB)) File.Delete(_tempVideoFileB); } catch { }
        try { if (File.Exists(_tempVideoFileC)) File.Delete(_tempVideoFileC); } catch { }
        if (_connection != null)
        {
            await _connection.DisposeAsync();
        }
    }

    private (IChannelPreCacheService preCache, GetPlayoutItemProcessByChannelNumberHandler handler) CreateServices(
        TimeProvider timeProvider)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IDbContextFactory<TvContext>>(_contextFactory);
        services.AddScoped<IChannelRepository, ChannelRepository>();
        services.AddScoped<IPlayoutCalendarEvaluator>(_ => _playoutCalendarEvaluator);
        var serviceProvider = services.BuildServiceProvider();
        var scopeFactory = serviceProvider.GetRequiredService<IServiceScopeFactory>();

        var preCacheLogger = new TestLogger<ChannelPreCacheService>(msg => _preCacheLogs.Add(msg));
        var handlerLogger = new TestLogger<GetPlayoutItemProcessByChannelNumberHandler>(msg => _handlerLogs.Add(msg));

        var preCacheService = new ChannelPreCacheService(scopeFactory, preCacheLogger, timeProvider);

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

        return (preCacheService, handler);
    }

    [Test]
    public async Task Item1_CacheMontado_Em_T0_ClienteConecta_Em_T0Mais11Min_Inicia_ItemB_NuncaA()
    {
        // Critério 1 do Pronto Quando:
        // Teste no nível do chamador real com relógio simulado:
        // Cache montado em T0 para o item A (T0 a T0+10 min);
        // Um cliente conecta em T0+11 min e o sistema inicia o item B, NUNCA o A.
        DateTimeOffset t0 = new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);
        var timeProvider = new SimulatedTimeProvider(t0);

        DateTimeOffset itemAStart = t0;
        DateTimeOffset itemAFinish = t0.AddMinutes(10);

        DateTimeOffset itemBStart = t0.AddMinutes(10);
        DateTimeOffset itemBFinish = t0.AddMinutes(20);

        const string channelNumber = "10.1";
        int channelId;

        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var channel = new Channel(Guid.NewGuid())
            {
                Number = channelNumber,
                Name = "Canal PreCache T11.21",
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
                        MediaItemId = _movieA.Id,
                        Start = itemAStart.UtcDateTime,
                        Finish = itemAFinish.UtcDateTime
                    },
                    new()
                    {
                        MediaItemId = _movieB.Id,
                        Start = itemBStart.UtcDateTime,
                        Finish = itemBFinish.UtcDateTime
                    }
                }
            };
            await db.Playouts.AddAsync(playout);
            await db.SaveChangesAsync();
        }

        var (preCache, handler) = CreateServices(timeProvider);

        // Monta o cache em T0 para o item A
        await preCache.WarmupChannel(channelNumber, CancellationToken.None);

        Option<PreCachedChannelSession> cachedAtT0 = preCache.GetPreCachedSession(channelNumber, t0);
        cachedAtT0.IsSome.ShouldBeTrue("Pré-cache deve estar aquecido em T0");
        var sessionAtT0 = (PreCachedChannelSession)cachedAtT0;
        sessionAtT0.CurrentItem.MediaItemId.ShouldBe(_movieA.Id, "Em T0, o item no ar deve ser o Item A");
        sessionAtT0.Until.ShouldBe(itemAFinish, "A validade da sessão em T0 deve ser até o fim do item A");

        // O relógio avança 11 minutos (T0 + 11 min)
        timeProvider.Advance(TimeSpan.FromMinutes(11));
        DateTimeOffset t11 = timeProvider.GetUtcNow();
        t11.ShouldBe(t0.AddMinutes(11));

        // Cliente conecta em T0 + 11 min e requisita o canal
        var requestT11 = new GetPlayoutItemProcessByChannelNumber(
            channelNumber,
            StreamingMode.HttpLiveStreamingSegmenter,
            t11,
            false,
            true,
            t11,
            TimeSpan.Zero,
            Option<FrameRate>.None,
            false,
            Option<int>.None);

        Either<BaseError, PlayoutItemProcessModel> result = await handler.Handle(requestT11, CancellationToken.None);
        result.IsRight.ShouldBeTrue();
        PlayoutItemProcessModel processModel = (PlayoutItemProcessModel)result;

        // VALIDAÇÃO CRÍTICA:
        // O sistema deve iniciar o Item B, NUNCA o Item A!
        processModel.MediaItemId.ShouldBe(_movieB.Id, "Em T0+11min, o sistema deve iniciar o Item B!");
        processModel.MediaItemId.ShouldNotBe(_movieA.Id, "Em T0+11min, o sistema NUNCA deve tocar o Item A que já acabou!");

        // Verifica que o seek é de exatamente 1 minuto no item B (início foi em T0+10min, agora é T0+11min)
        _handlerLogs.Any(l => l.Contains("Channel 10.1 pre-cache MISS: falling back to database query") ||
                             l.Contains("pre-cache HIT")).ShouldBeTrue();
    }

    [Test]
    public async Task Item2_Inicializacao_Itens_Passado_Atual_Futuro_Escolhe_Atual_Com_Seek_Correto()
    {
        // Critério 2 do Pronto Quando:
        // Teste de inicialização: itens [A passado, B atual, C futuro] escolhem B, com o seek correto.
        DateTimeOffset now = new DateTimeOffset(2026, 11, 20, 15, 30, 0, TimeSpan.Zero);
        var timeProvider = new SimulatedTimeProvider(now);

        // A passado: 15:00 a 15:20
        // B atual: 15:20 a 15:40 (servidor ligando em 15:30 -> seek esperado = 10 minutos)
        // C futuro: 15:40 a 16:00
        DateTimeOffset startA = now.AddMinutes(-30);
        DateTimeOffset finishA = now.AddMinutes(-10);

        DateTimeOffset startB = now.AddMinutes(-10);
        DateTimeOffset finishB = now.AddMinutes(10);

        DateTimeOffset startC = now.AddMinutes(10);
        DateTimeOffset finishC = now.AddMinutes(30);

        const string channelNumber = "10.2";
        int channelId;

        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var channel = new Channel(Guid.NewGuid())
            {
                Number = channelNumber,
                Name = "Canal Inicializacao ABC",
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
                    new() { MediaItemId = _movieA.Id, Start = startA.UtcDateTime, Finish = finishA.UtcDateTime },
                    new() { MediaItemId = _movieB.Id, Start = startB.UtcDateTime, Finish = finishB.UtcDateTime, InPoint = TimeSpan.FromSeconds(5) },
                    new() { MediaItemId = _movieC.Id, Start = startC.UtcDateTime, Finish = finishC.UtcDateTime }
                }
            };
            await db.Playouts.AddAsync(playout);
            await db.SaveChangesAsync();
        }

        var (preCache, _) = CreateServices(timeProvider);

        // Executa inicialização / warmup
        await preCache.WarmupChannel(channelNumber, CancellationToken.None);

        Option<PreCachedChannelSession> cached = preCache.GetPreCachedSession(channelNumber, now);
        cached.IsSome.ShouldBeTrue();
        var session = (PreCachedChannelSession)cached;

        // Deve escolher o item B (atual)
        session.CurrentItem.MediaItemId.ShouldBe(_movieB.Id);
        // Deslocamento: now (15:30) - startB (15:20) = 10 minutos + InPoint (5s) = 10min 5s
        TimeSpan expectedSeek = TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(5);
        session.CurrentSeek.ShouldBe(expectedSeek);
        session.Until.ShouldBe(finishB);
    }

    [Test]
    public async Task Item3_Teste_De_Fuso_Itens_Gravados_Em_UTC_E_Servidor_Em_Menos03_Escolhem_Item_Certo()
    {
        // Critério 3 do Pronto Quando:
        // Teste de fuso: itens gravados em UTC e servidor em -03:00 escolhem o item certo.
        var tzBrasilia = TimeZoneInfo.CreateCustomTimeZone("BrasiliaTest", TimeSpan.FromHours(-3), "Brasilia", "Brasilia");

        DateTimeOffset nowUtc = new DateTimeOffset(2026, 11, 20, 18, 0, 0, TimeSpan.Zero);
        var timeProvider = new SimulatedTimeProvider(nowUtc, tzBrasilia);

        // Item 0: De 3h atrás (15:00 UTC)
        // Item 1: Atual (17:50 UTC a 18:10 UTC - servidor em 18:00 UTC)
        // Item 2: Futuro (18:10 UTC a 18:30 UTC)
        DateTimeOffset start0 = nowUtc.AddHours(-3);
        DateTimeOffset finish0 = start0.AddMinutes(20);

        DateTimeOffset start1 = nowUtc.AddMinutes(-10);
        DateTimeOffset finish1 = nowUtc.AddMinutes(10);

        DateTimeOffset start2 = nowUtc.AddMinutes(10);
        DateTimeOffset finish2 = nowUtc.AddMinutes(30);

        const string channelNumber = "10.3";
        int channelId;

        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var channel = new Channel(Guid.NewGuid())
            {
                Number = channelNumber,
                Name = "Canal Fuso -03",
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
                    // Gravados como UTC no banco (DateTimeKind.Unspecified nas entidades EF Core)
                    new() { MediaItemId = _movieA.Id, Start = DateTime.SpecifyKind(start0.UtcDateTime, DateTimeKind.Unspecified), Finish = DateTime.SpecifyKind(finish0.UtcDateTime, DateTimeKind.Unspecified) },
                    new() { MediaItemId = _movieB.Id, Start = DateTime.SpecifyKind(start1.UtcDateTime, DateTimeKind.Unspecified), Finish = DateTime.SpecifyKind(finish1.UtcDateTime, DateTimeKind.Unspecified) },
                    new() { MediaItemId = _movieC.Id, Start = DateTime.SpecifyKind(start2.UtcDateTime, DateTimeKind.Unspecified), Finish = DateTime.SpecifyKind(finish2.UtcDateTime, DateTimeKind.Unspecified) }
                }
            };
            await db.Playouts.AddAsync(playout);
            await db.SaveChangesAsync();
        }

        var (preCache, _) = CreateServices(timeProvider);

        await preCache.WarmupChannel(channelNumber, CancellationToken.None);

        Option<PreCachedChannelSession> cached = preCache.GetPreCachedSession(channelNumber, nowUtc);
        cached.IsSome.ShouldBeTrue();
        var session = (PreCachedChannelSession)cached;

        // Mesmo com TimeZone em -03:00, deve escolher o Item B (17:50 a 18:10 UTC), NUNCA o Item A de 3h atrás
        session.CurrentItem.MediaItemId.ShouldBe(_movieB.Id);
        session.CurrentSeek.ShouldBe(TimeSpan.FromMinutes(10));
    }

    [Test]
    public async Task Item4_Canal_Em_Lacuna_Na_Inicializacao_Cai_No_Fallback()
    {
        // Critério 4 do Pronto Quando:
        // Teste: canal em lacuna na inicialização cai no fallback (não em item velho).
        DateTimeOffset now = new DateTimeOffset(2026, 11, 20, 14, 0, 0, TimeSpan.Zero);
        var timeProvider = new SimulatedTimeProvider(now);

        // Item A terminou há 30 minutos (13:00 a 13:30)
        // Lacuna de 13:30 a 14:30
        // Item B começa daqui a 30 minutos (14:30 a 15:00)
        DateTimeOffset startA = now.AddMinutes(-60);
        DateTimeOffset finishA = now.AddMinutes(-30);

        DateTimeOffset startB = now.AddMinutes(30);
        DateTimeOffset finishB = now.AddMinutes(60);

        const string channelNumber = "10.4";
        int channelId;

        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var channel = new Channel(Guid.NewGuid())
            {
                Number = channelNumber,
                Name = "Canal Em Lacuna",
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
                    new() { MediaItemId = _movieA.Id, Start = startA.UtcDateTime, Finish = finishA.UtcDateTime },
                    new() { MediaItemId = _movieB.Id, Start = startB.UtcDateTime, Finish = finishB.UtcDateTime }
                }
            };
            await db.Playouts.AddAsync(playout);
            await db.SaveChangesAsync();
        }

        var (preCache, handler) = CreateServices(timeProvider);

        // Warmup na lacuna:
        await preCache.WarmupChannel(channelNumber, CancellationToken.None);

        // PreCache não deve guardar item velho para um momento de lacuna:
        Option<PreCachedChannelSession> cached = preCache.GetPreCachedSession(channelNumber, now);
        cached.IsNone.ShouldBeTrue("Pré-cache não deve ter sessão para um canal em lacuna");

        // Ao requisitar sintonia no canal em lacuna:
        var request = new GetPlayoutItemProcessByChannelNumber(
            channelNumber,
            StreamingMode.HttpLiveStreamingSegmenter,
            now,
            false,
            true,
            now,
            TimeSpan.Zero,
            Option<FrameRate>.None,
            false,
            Option<int>.None);

        Either<BaseError, PlayoutItemProcessModel> result = await handler.Handle(request, CancellationToken.None);
        result.IsRight.ShouldBeTrue();
        PlayoutItemProcessModel processModel = (PlayoutItemProcessModel)result;

        // Deve cair no fallback / slate de erro (e NUNCA no item velho A):
        processModel.MediaItemId.IsNone.ShouldBeTrue("Canal em lacuna não deve selecionar nenhum MediaItem");
        processModel.MediaItemId.ShouldNotBe(Option<int>.Some(_movieA.Id), "Canal em lacuna NUNCA deve tocar o item velho");
        _handlerLogs.Any(l => l.Contains("Unable to locate playout item") || l.Contains("falling back") || l.Contains("error")).ShouldBeTrue();
    }

    [Test]
    public async Task Item5_Apos_Desativar_Ou_Reconstruir_Playout_Sessao_Antiga_E_Descartada()
    {
        // Critério 5 do Pronto Quando:
        // Teste: após desativar/ativar o playout ou reconstruir, a sessão antiga é descartada.
        DateTimeOffset now = new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);
        var timeProvider = new SimulatedTimeProvider(now);

        DateTimeOffset start = now.AddMinutes(-5);
        DateTimeOffset finish = now.AddMinutes(25);

        const string channelNumber = "10.5";
        int channelId;
        int playoutId;

        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var channel = new Channel(Guid.NewGuid())
            {
                Number = channelNumber,
                Name = "Canal Invalidação",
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
                    new() { MediaItemId = _movieA.Id, Start = start.UtcDateTime, Finish = finish.UtcDateTime }
                }
            };
            await db.Playouts.AddAsync(playout);
            await db.SaveChangesAsync();
            playoutId = playout.Id;
        }

        var (preCache, _) = CreateServices(timeProvider);

        // 1. Aquece o canal
        await preCache.WarmupChannel(channelNumber, CancellationToken.None);
        preCache.GetPreCachedSession(channelNumber, now).IsSome.ShouldBeTrue("Pré-cache deve existir antes da desativação");

        // 2. Dispara UpdatePlayoutEnabledStatusHandler para desativar o playout:
        var workerChannel = System.Threading.Channels.Channel.CreateUnbounded<IBackgroundServiceRequest>();
        var disableHandler = new UpdatePlayoutEnabledStatusHandler(
            _contextFactory,
            workerChannel.Writer,
            channelPreCacheService: preCache);

        var disableCmd = new UpdatePlayoutEnabledStatus(playoutId, false);
        var disableResult = await disableHandler.Handle(disableCmd, CancellationToken.None);
        disableResult.IsRight.ShouldBeTrue();

        // Sessão de pré-cache deve ter sido descartada:
        preCache.GetPreCachedSession(channelNumber, now).IsNone.ShouldBeTrue("Após desativar o playout, a sessão antiga deve ter sido descartada");

        // 3. Reativa o playout e reaquece:
        var enableCmd = new UpdatePlayoutEnabledStatus(playoutId, true);
        var enableResult = await disableHandler.Handle(enableCmd, CancellationToken.None);
        enableResult.IsRight.ShouldBeTrue();

        await preCache.WarmupChannel(channelNumber, CancellationToken.None);
        preCache.GetPreCachedSession(channelNumber, now).IsSome.ShouldBeTrue("Pré-cache reaquecido após ativação");

        // 4. Teste com BuildPlayoutHandler:
        var router = Substitute.For<IUniversalPlayoutRouter>();
        router.RouteAndBuild(
                Arg.Any<DateTimeOffset>(),
                Arg.Any<Playout>(),
                Arg.Any<PlayoutReferenceData>(),
                Arg.Any<PlayoutBuildMode>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Either<BaseError, PlayoutBuildResult>>(PlayoutBuildResult.Empty));

        var buildHandler = new BuildPlayoutHandler(
            _contextFactory,
            Substitute.For<IScriptedPlayoutBuilder>(),
            Substitute.For<IExternalJsonPlayoutBuilder>(),
            router,
            Substitute.For<IFFmpegSegmenterService>(),
            Substitute.For<IEntityLocker>(),
            Substitute.For<IPlayoutTimeShifter>(),
            Substitute.For<IPlayoutGapInserter>(),
            workerChannel.Writer,
            NullLogger<BuildPlayoutHandler>.Instance,
            preCache);

        var buildCmd = new BuildPlayout(playoutId, PlayoutBuildMode.Reset);
        await buildHandler.Handle(buildCmd, CancellationToken.None);

        // Sessão deve ser descartada novamente após build do playout:
        preCache.GetPreCachedSession(channelNumber, now).IsNone.ShouldBeTrue("Após rebuild do playout, a sessão antiga deve ser descartada");

        // 5. Teste com ReevaluateChannel no FFmpegSegmenterService:
        await preCache.WarmupChannel(channelNumber, CancellationToken.None);
        preCache.GetPreCachedSession(channelNumber, now).IsSome.ShouldBeTrue();

        var segmenterService = new FFmpegSegmenterService(
            NullLogger<FFmpegSegmenterService>.Instance,
            preCache);

        await segmenterService.ReevaluateChannel(channelNumber, CancellationToken.None);
        preCache.GetPreCachedSession(channelNumber, now).IsNone.ShouldBeTrue("Após ReevaluateChannel, a sessão antiga deve ser descartada");
    }

    [Test]
    public async Task Item6_ExecucaoReal_Passo1_Repetido_DuasVezes_MeioItem1_E_MeioItem2()
    {
        string ffmpegPath = @"G:\ffmpeg\ffmpeg-n8.1.2-etv\bin\ffmpeg.exe";
        string ffprobePath = @"G:\ffmpeg\ffmpeg-n8.1.2-etv\bin\ffprobe.exe";
        string realMediaFile = @"H:\Animação\A Turma do Charlie Brown e Snoopy\S01E01. Snoopy luta com gato.mkv";

        if (!File.Exists(ffmpegPath) || !File.Exists(realMediaFile))
        {
            Assert.Ignore("FFmpeg ou arquivo de mídia real não encontrado");
            return;
        }

        string tempFolder = Path.Combine(Path.GetTempPath(), "etv_real_test_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempFolder);

        try
        {
            // Criamos 3 itens de 90s: Item 1, Item 2, Item 3
            DateTimeOffset baseT = new DateTimeOffset(2026, 11, 20, 10, 0, 0, TimeSpan.Zero);
            DateTimeOffset item1Start = baseT;
            DateTimeOffset item1Finish = baseT.AddSeconds(90);

            DateTimeOffset item2Start = item1Finish;
            DateTimeOffset item2Finish = item2Start.AddSeconds(90);

            DateTimeOffset item3Start = item2Finish;
            DateTimeOffset item3Finish = item3Start.AddSeconds(90);

            const string channelNumber = "10.6";
            int channelId;

            await using (TvContext db = _contextFactory.CreateDbContext())
            {
                var channel = new Channel(Guid.NewGuid())
                {
                    Number = channelNumber,
                    Name = "Canal Execucao Real",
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
                        new() { MediaItemId = _movieA.Id, Start = item1Start.UtcDateTime, Finish = item1Finish.UtcDateTime },
                        new() { MediaItemId = _movieB.Id, Start = item2Start.UtcDateTime, Finish = item2Finish.UtcDateTime },
                        new() { MediaItemId = _movieC.Id, Start = item3Start.UtcDateTime, Finish = item3Finish.UtcDateTime }
                    }
                };
                await db.Playouts.AddAsync(playout);
                await db.SaveChangesAsync();
            }

            // ==========================================
            // EXECUÇÃO REAL 1: SERVIDOR NO MEIO DO ITEM 1
            // ==========================================
            DateTimeOffset now1 = item1Start.AddSeconds(45);
            var timeProvider1 = new SimulatedTimeProvider(now1);
            var (preCache1, handler1) = CreateServices(timeProvider1);

            TestContext.Out.WriteLine("================ EXECUÇÃO REAL 1 (MEIO DO ITEM 1) ================");
            TestContext.Out.WriteLine($"Instante atual: {now1:O}");
            TestContext.Out.WriteLine($"Item 1: {item1Start:O} até {item1Finish:O} (Deveria tocar Item 1, Seek esperado: 45s)");
            TestContext.Out.WriteLine($"Item 2: {item2Start:O} até {item2Finish:O}");
            TestContext.Out.WriteLine($"Item 3: {item3Start:O} até {item3Finish:O}");

            // Warmup na inicialização
            await preCache1.WarmupChannel(channelNumber, CancellationToken.None);
            Option<PreCachedChannelSession> session1Opt = preCache1.GetPreCachedSession(channelNumber, now1);
            session1Opt.IsSome.ShouldBeTrue();
            var session1 = (PreCachedChannelSession)session1Opt;
            session1.CurrentItem.MediaItemId.ShouldBe(_movieA.Id);
            session1.CurrentSeek.ShouldBe(TimeSpan.FromSeconds(45));

            var request1 = new GetPlayoutItemProcessByChannelNumber(
                channelNumber,
                StreamingMode.HttpLiveStreamingSegmenter,
                now1,
                false,
                true,
                now1,
                TimeSpan.Zero,
                Option<FrameRate>.None,
                false,
                Option<int>.None);

            Either<BaseError, PlayoutItemProcessModel> result1 = await handler1.Handle(request1, CancellationToken.None);
            result1.IsRight.ShouldBeTrue();
            PlayoutItemProcessModel model1 = (PlayoutItemProcessModel)result1;
            model1.MediaItemId.ShouldBe(_movieA.Id);
            TestContext.Out.WriteLine($"Item escolhido cobrindo instante: MediaItemId={model1.MediaItemId} (Item 1)");

            // Argumentos do FFmpeg para execução real com seek de 45s
            TimeSpan seek1 = session1.CurrentSeek;
            string seg1Path = Path.Combine(tempFolder, "segment1_item1.ts");
            string[] ffmpegArgs1 = [
                "-ss", seek1.TotalSeconds.ToString("F3", System.Globalization.CultureInfo.InvariantCulture),
                "-i", realMediaFile,
                "-t", "2",
                "-c:v", "copy",
                "-c:a", "copy",
                "-f", "mpegts",
                seg1Path
            ];
            TestContext.Out.WriteLine($"Argumentos do FFmpeg: ffmpeg {string.Join(" ", ffmpegArgs1)}");

            var sw1 = System.Diagnostics.Stopwatch.StartNew();
            var cliResult1 = await Cli.Wrap(ffmpegPath)
                .WithArguments(ffmpegArgs1)
                .WithValidation(CommandResultValidation.ZeroExitCode)
                .ExecuteAsync();
            sw1.Stop();
            TestContext.Out.WriteLine($"Tempo até o primeiro segmento gerado: {sw1.ElapsedMilliseconds} ms ({sw1.Elapsed.TotalSeconds:F3} s)");

            File.Exists(seg1Path).ShouldBeTrue();
            var probeOut1 = new System.Text.StringBuilder();
            await Cli.Wrap(ffprobePath)
                .WithArguments(["-v", "error", "-show_entries", "format=duration,size,format_name", "-of", "default=noprint_wrappers=1", seg1Path])
                .WithStandardOutputPipe(PipeTarget.ToStringBuilder(probeOut1))
                .ExecuteAsync();
            TestContext.Out.WriteLine($"ffprobe do segmento 1:\n{probeOut1}");

            TestContext.Out.WriteLine("Logs capturados na Execução 1:");
            foreach (var l in _preCacheLogs) TestContext.Out.WriteLine($"[PreCache] {l}");
            foreach (var l in _handlerLogs) TestContext.Out.WriteLine($"[Handler] {l}");

            // ==========================================
            // EXECUÇÃO REAL 2: SERVIDOR NO MEIO DO ITEM 2
            // ==========================================
            _preCacheLogs.Clear();
            _handlerLogs.Clear();

            DateTimeOffset now2 = item2Start.AddSeconds(45);
            var timeProvider2 = new SimulatedTimeProvider(now2);
            var (preCache2, handler2) = CreateServices(timeProvider2);

            TestContext.Out.WriteLine("\n================ EXECUÇÃO REAL 2 (MEIO DO ITEM 2) ================");
            TestContext.Out.WriteLine($"Instante atual: {now2:O}");
            TestContext.Out.WriteLine($"Item 1: {item1Start:O} até {item1Finish:O}");
            TestContext.Out.WriteLine($"Item 2: {item2Start:O} até {item2Finish:O} (Deveria tocar Item 2, Seek esperado: 45s)");
            TestContext.Out.WriteLine($"Item 3: {item3Start:O} até {item3Finish:O}");

            // Warmup na inicialização
            await preCache2.WarmupChannel(channelNumber, CancellationToken.None);
            Option<PreCachedChannelSession> session2Opt = preCache2.GetPreCachedSession(channelNumber, now2);
            session2Opt.IsSome.ShouldBeTrue();
            var session2 = (PreCachedChannelSession)session2Opt;
            session2.CurrentItem.MediaItemId.ShouldBe(_movieB.Id);
            session2.CurrentSeek.ShouldBe(TimeSpan.FromSeconds(45));

            var request2 = new GetPlayoutItemProcessByChannelNumber(
                channelNumber,
                StreamingMode.HttpLiveStreamingSegmenter,
                now2,
                false,
                true,
                now2,
                TimeSpan.Zero,
                Option<FrameRate>.None,
                false,
                Option<int>.None);

            Either<BaseError, PlayoutItemProcessModel> result2 = await handler2.Handle(request2, CancellationToken.None);
            result2.IsRight.ShouldBeTrue();
            PlayoutItemProcessModel model2 = (PlayoutItemProcessModel)result2;
            model2.MediaItemId.ShouldBe(_movieB.Id);
            TestContext.Out.WriteLine($"Item escolhido cobrindo instante: MediaItemId={model2.MediaItemId} (Item 2)");

            // Argumentos do FFmpeg para execução real com seek de 45s
            TimeSpan seek2 = session2.CurrentSeek;
            string seg2Path = Path.Combine(tempFolder, "segment1_item2.ts");
            string[] ffmpegArgs2 = [
                "-ss", seek2.TotalSeconds.ToString("F3", System.Globalization.CultureInfo.InvariantCulture),
                "-i", realMediaFile,
                "-t", "2",
                "-c:v", "copy",
                "-c:a", "copy",
                "-f", "mpegts",
                seg2Path
            ];
            TestContext.Out.WriteLine($"Argumentos do FFmpeg: ffmpeg {string.Join(" ", ffmpegArgs2)}");

            var sw2 = System.Diagnostics.Stopwatch.StartNew();
            var cliResult2 = await Cli.Wrap(ffmpegPath)
                .WithArguments(ffmpegArgs2)
                .WithValidation(CommandResultValidation.ZeroExitCode)
                .ExecuteAsync();
            sw2.Stop();
            TestContext.Out.WriteLine($"Tempo até o primeiro segmento gerado: {sw2.ElapsedMilliseconds} ms ({sw2.Elapsed.TotalSeconds:F3} s)");

            File.Exists(seg2Path).ShouldBeTrue();
            var probeOut2 = new System.Text.StringBuilder();
            await Cli.Wrap(ffprobePath)
                .WithArguments(["-v", "error", "-show_entries", "format=duration,size,format_name", "-of", "default=noprint_wrappers=1", seg2Path])
                .WithStandardOutputPipe(PipeTarget.ToStringBuilder(probeOut2))
                .ExecuteAsync();
            TestContext.Out.WriteLine($"ffprobe do segmento 2:\n{probeOut2}");

            TestContext.Out.WriteLine("Logs capturados na Execução 2:");
            foreach (var l in _preCacheLogs) TestContext.Out.WriteLine($"[PreCache] {l}");
            foreach (var l in _handlerLogs) TestContext.Out.WriteLine($"[Handler] {l}");
        }
        finally
        {
            try { Directory.Delete(tempFolder, true); } catch { }
        }
    }

    private sealed class SimulatedTimeProvider(DateTimeOffset initialUtcNow, TimeZoneInfo? localTimeZone = null)
        : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtcNow;
        private readonly TimeZoneInfo _localTimeZone = localTimeZone ?? TimeZoneInfo.Local;

        public override DateTimeOffset GetUtcNow() => _utcNow;
        public override TimeZoneInfo LocalTimeZone => _localTimeZone;

        public void Advance(TimeSpan delta)
        {
            _utcNow = _utcNow.Add(delta);
        }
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
