using System.Collections.Immutable;
using System.Data.Common;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Filler;
using ErsatzTV.Core.Interfaces.Emby;
using ErsatzTV.Core.Interfaces.FFmpeg;
using ErsatzTV.Core.Interfaces.Jellyfin;
using ErsatzTV.Core.Interfaces.Metadata;
using ErsatzTV.Core.Interfaces.Plex;
using ErsatzTV.Core.Interfaces.Scheduling;
using ErsatzTV.Core.Interfaces.Streaming;
using ErsatzTV.Infrastructure;
using ErsatzTV.Infrastructure.Data;
using ErsatzTV.Infrastructure.Scheduling;
using LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NUnit.Framework;
using Shouldly;
using Testably.Abstractions.Testing;
using Next = ErsatzTV.Core.Next;

namespace ErsatzTV.Tests.Playouts;

[TestFixture]
public class SyncNextPlayoutHandlerTests
{
    private DbConnection _connection = null!;
    private DbContextOptions<TvContext> _contextOptions = null!;
    private TestDbContextFactory _contextFactory = null!;
    private MockFileSystem _fileSystem = null!;
    private ILocalFileSystem _localFileSystem = null!;
    private IChannelFallbackSlateService _fallbackSlateService = null!;
    private PlayoutItemConverter _playoutItemConverter = null!;
    private SyncNextPlayoutHandler _handler = null!;

    private const string VideoPath1 = "/media/video1.mp4";
    private const string VideoPath2 = "/media/video2.mp4";
    private const string FallbackVideo1Path = "/media/fallback1.mp4";
    private const string FallbackVideo2Path = "/media/fallback2.mp4";
    private const string FallbackImagePath = "/media/fallback_image.png";

    private int _ffmpegProfileId;
    private int _libraryPathId;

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

        var resolution = new Resolution { Name = "1920x1080", Width = 1920, Height = 1080 };
        var profile = new FFmpegProfile { Name = "Test Profile", Resolution = resolution, FrameRate = "30" };
        await dbContext.FFmpegProfiles.AddAsync(profile);

        var mediaSource = new LocalMediaSource();
        var library = new LocalLibrary
        {
            Name = "Test Library",
            MediaKind = LibraryMediaKind.Movies,
            MediaSource = mediaSource
        };
        var libraryPath = new LibraryPath { Path = "/media", Library = library };
        await dbContext.LocalMediaSources.AddAsync(mediaSource);
        await dbContext.LocalLibraries.AddAsync(library);
        await dbContext.LibraryPaths.AddAsync(libraryPath);
        await dbContext.SaveChangesAsync();

        _ffmpegProfileId = profile.Id;
        _libraryPathId = libraryPath.Id;

        _fileSystem = new MockFileSystem();
        _fileSystem.Directory.CreateDirectory("/media");
        _fileSystem.File.WriteAllText(VideoPath1, string.Empty);
        _fileSystem.File.WriteAllText(VideoPath2, string.Empty);
        _fileSystem.File.WriteAllText(FallbackVideo1Path, string.Empty);
        _fileSystem.File.WriteAllText(FallbackVideo2Path, string.Empty);
        _fileSystem.File.WriteAllText(FallbackImagePath, string.Empty);

        _localFileSystem = Substitute.For<ILocalFileSystem>();
        _localFileSystem.When(x => x.EnsureFolderExists(Arg.Any<string>()))
            .Do(ci => _fileSystem.Directory.CreateDirectory(ci.Arg<string>()));
        _fallbackSlateService = Substitute.For<IChannelFallbackSlateService>();

        var plex = Substitute.For<IPlexPathReplacementService>();
        var jellyfin = Substitute.For<IJellyfinPathReplacementService>();
        var emby = Substitute.For<IEmbyPathReplacementService>();

        var selector = Substitute.For<IFFmpegStreamSelector>();
        selector.SelectSubtitleStream(default!, default!, default!, default, default, default)
            .ReturnsForAnyArgs(call => Task.FromResult(call.Arg<ImmutableList<Subtitle>>().HeadOrNone()));

        _playoutItemConverter = new PlayoutItemConverter(
            _fileSystem,
            plex,
            jellyfin,
            emby,
            Substitute.For<ICustomStreamSelector>(),
            selector,
            _contextFactory,
            NullLogger<PlayoutItemConverter>.Instance);

        _handler = new SyncNextPlayoutHandler(
            _playoutItemConverter,
            _fileSystem,
            _localFileSystem,
            _contextFactory,
            _fallbackSlateService,
            NullLogger<SyncNextPlayoutHandler>.Instance);
    }

    [TearDown]
    public async Task TearDown()
    {
        await _connection.DisposeAsync();
    }

    [Test]
    public async Task Handle_WithCollectionFallback_ShouldFillGapWithCollectionItemsInLoop()
    {
        await using TvContext dbContext = _contextFactory.CreateDbContext();

        var collection = new Collection { Name = "Fallback Collection" };
        await dbContext.Collections.AddAsync(collection);

        // Fallback collection items: 2 vídeos de 30 minutos (1800s)
        var fallbackMovie1 = CreateMovie(FallbackVideo1Path, _libraryPathId, TimeSpan.FromMinutes(30));
        var fallbackMovie2 = CreateMovie(FallbackVideo2Path, _libraryPathId, TimeSpan.FromMinutes(30));
        await dbContext.Movies.AddRangeAsync(fallbackMovie1, fallbackMovie2);
        await dbContext.SaveChangesAsync();

        var channel = new Channel(Guid.NewGuid())
        {
            Number = "1",
            Name = "Channel 1",
            FFmpegProfileId = _ffmpegProfileId,
            FallbackSlate = new ChannelFallbackSlate
            {
                Mode = FallbackSlateMode.Collection,
                CollectionId = collection.Id,
                IsLoop = true
            }
        };
        await dbContext.Channels.AddAsync(channel);

        var playout = new Playout
        {
            Channel = channel,
            DaysToBuild = 2
        };
        await dbContext.Playouts.AddAsync(playout);

        // Playout com lacuna de 2 horas: Item 1 termina em T0+1h, Item 2 começa em T0+3h
        DateTime baseTime = DateTime.UtcNow.Date.AddHours(8); // 08:00 UTC hoje
        var movie1 = CreateMovie(VideoPath1, _libraryPathId, TimeSpan.FromHours(1));
        var movie2 = CreateMovie(VideoPath2, _libraryPathId, TimeSpan.FromHours(1));
        await dbContext.Movies.AddRangeAsync(movie1, movie2);
        await dbContext.SaveChangesAsync();

        var item1 = new PlayoutItem
        {
            Playout = playout,
            MediaItem = movie1,
            MediaItemId = movie1.Id,
            Start = baseTime, // 08:00
            Finish = baseTime.AddHours(1) // 09:00
        };

        var item2 = new PlayoutItem
        {
            Playout = playout,
            MediaItem = movie2,
            MediaItemId = movie2.Id,
            Start = baseTime.AddHours(3), // 11:00 (lacuna de 2 horas entre 09:00 e 11:00)
            Finish = baseTime.AddHours(4) // 12:00
        };

        await dbContext.PlayoutItems.AddRangeAsync(item1, item2);
        await dbContext.SaveChangesAsync();

        _fallbackSlateService.GetFallbackMediaItems(Arg.Any<Channel>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new List<MediaItem> { fallbackMovie1, fallbackMovie2 }));

        // Executa sync
        await _handler.Handle(new SyncNextPlayout("1"), CancellationToken.None);

        // Verifica os JSONs gravados
        List<Next.Playout> playouts = LoadGeneratedPlayouts("1");
        playouts.ShouldNotBeEmpty();

        List<Next.PlayoutItem> allItems = playouts.SelectMany(p => p.Items).OrderBy(i => i.Start).ToList();

        // Deve conter os 2 itens principais e os itens de fallback que cobriram a lacuna de 2 horas (4 fatias de 30 min)
        List<Next.PlayoutItem> gapItems = allItems
            .Where(i => i.Start >= item1.FinishOffset && i.Finish <= item2.StartOffset)
            .ToList();

        gapItems.Count.ShouldBe(4); // 2 horas / 30 minutos = 4 itens em sequência alternada
        gapItems[0].Source!.Path.ShouldBe(FallbackVideo1Path);
        gapItems[1].Source!.Path.ShouldBe(FallbackVideo2Path);
        gapItems[2].Source!.Path.ShouldBe(FallbackVideo1Path);
        gapItems[3].Source!.Path.ShouldBe(FallbackVideo2Path);

        // A lacuna foi totalmente coberta sem sobreposição
        gapItems[0].Start.ShouldBe(item1.FinishOffset);
        gapItems[0].Finish.ShouldBe(gapItems[1].Start);
        gapItems[1].Finish.ShouldBe(gapItems[2].Start);
        gapItems[2].Finish.ShouldBe(gapItems[3].Start);
        gapItems[3].Finish.ShouldBe(item2.StartOffset);
    }

    [Test]
    public async Task Handle_WithSingleMediaFallback_Image_ShouldFillGapWithImageSlicesInLoop()
    {
        await using TvContext dbContext = _contextFactory.CreateDbContext();

        var fallbackImage = CreateImage(FallbackImagePath, _libraryPathId);
        await dbContext.Images.AddAsync(fallbackImage);
        await dbContext.SaveChangesAsync();

        var channel = new Channel(Guid.NewGuid())
        {
            Number = "2",
            Name = "Channel 2",
            FFmpegProfileId = _ffmpegProfileId,
            FallbackSlate = new ChannelFallbackSlate
            {
                Mode = FallbackSlateMode.SingleMedia,
                MediaItemId = fallbackImage.Id,
                IsLoop = true
            }
        };
        await dbContext.Channels.AddAsync(channel);

        var playout = new Playout
        {
            Channel = channel,
            DaysToBuild = 2
        };
        await dbContext.Playouts.AddAsync(playout);

        DateTime baseTime = DateTime.UtcNow.Date.AddHours(14);
        var movie1 = CreateMovie(VideoPath1, _libraryPathId, TimeSpan.FromMinutes(10));
        var movie2 = CreateMovie(VideoPath2, _libraryPathId, TimeSpan.FromMinutes(10));
        await dbContext.Movies.AddRangeAsync(movie1, movie2);
        await dbContext.SaveChangesAsync();

        // Gap de 90 segundos entre Item 1 e Item 2
        var item1 = new PlayoutItem
        {
            Playout = playout,
            MediaItem = movie1,
            MediaItemId = movie1.Id,
            Start = baseTime,
            Finish = baseTime.AddMinutes(10)
        };

        var item2 = new PlayoutItem
        {
            Playout = playout,
            MediaItem = movie2,
            MediaItemId = movie2.Id,
            Start = baseTime.AddMinutes(10).AddSeconds(90),
            Finish = baseTime.AddMinutes(20).AddSeconds(90)
        };

        await dbContext.PlayoutItems.AddRangeAsync(item1, item2);
        await dbContext.SaveChangesAsync();

        _fallbackSlateService.GetFallbackMediaItems(Arg.Any<Channel>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new List<MediaItem> { fallbackImage }));

        await _handler.Handle(new SyncNextPlayout("2"), CancellationToken.None);

        List<Next.Playout> playouts = LoadGeneratedPlayouts("2");
        playouts.ShouldNotBeEmpty();

        List<Next.PlayoutItem> allItems = playouts.SelectMany(p => p.Items).OrderBy(i => i.Start).ToList();

        // Deve conter 3 fatias de 30 segundos da imagem no gap de 90s
        List<Next.PlayoutItem> gapItems = allItems
            .Where(i => i.Start >= item1.FinishOffset && i.Finish <= item2.StartOffset)
            .ToList();

        gapItems.Count.ShouldBe(3);
        gapItems.All(g => g.Source!.Path == FallbackImagePath).ShouldBeTrue();
        gapItems[0].Start.ShouldBe(item1.FinishOffset);
        gapItems[2].Finish.ShouldBe(item2.StartOffset);
    }

    [Test]
    public async Task Handle_WithDisabledFallback_ShouldNotFillGap()
    {
        await using TvContext dbContext = _contextFactory.CreateDbContext();

        var channel = new Channel(Guid.NewGuid())
        {
            Number = "3",
            Name = "Channel 3",
            FFmpegProfileId = _ffmpegProfileId,
            FallbackSlate = new ChannelFallbackSlate
            {
                Mode = FallbackSlateMode.Disabled
            }
        };
        await dbContext.Channels.AddAsync(channel);

        var playout = new Playout
        {
            Channel = channel,
            DaysToBuild = 2
        };
        await dbContext.Playouts.AddAsync(playout);

        DateTime baseTime = DateTime.UtcNow.Date.AddHours(16);
        var movie1 = CreateMovie(VideoPath1, _libraryPathId, TimeSpan.FromHours(1));
        var movie2 = CreateMovie(VideoPath2, _libraryPathId, TimeSpan.FromHours(1));
        await dbContext.Movies.AddRangeAsync(movie1, movie2);
        await dbContext.SaveChangesAsync();

        var item1 = new PlayoutItem
        {
            Playout = playout,
            MediaItem = movie1,
            MediaItemId = movie1.Id,
            Start = baseTime,
            Finish = baseTime.AddHours(1)
        };

        var item2 = new PlayoutItem
        {
            Playout = playout,
            MediaItem = movie2,
            MediaItemId = movie2.Id,
            Start = baseTime.AddHours(3), // Lacuna de 2 horas
            Finish = baseTime.AddHours(4)
        };

        await dbContext.PlayoutItems.AddRangeAsync(item1, item2);
        await dbContext.SaveChangesAsync();

        _fallbackSlateService.GetFallbackMediaItems(Arg.Any<Channel>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new List<MediaItem>()));

        await _handler.Handle(new SyncNextPlayout("3"), CancellationToken.None);

        List<Next.Playout> playouts = LoadGeneratedPlayouts("3");
        playouts.ShouldNotBeEmpty();

        List<Next.PlayoutItem> allItems = playouts.SelectMany(p => p.Items).OrderBy(i => i.Start).ToList();

        // Na lacuna de 2 horas entre item1 e item2, não deve haver NENHUM item inserido (gap para tela preta)
        List<Next.PlayoutItem> gapItems = allItems
            .Where(i => i.Start >= item1.FinishOffset && i.Finish <= item2.StartOffset)
            .ToList();

        gapItems.ShouldBeEmpty();

        // Apenas os 2 itens reais do playout devem estar presentes
        allItems.Count(i => i.Source?.Path == VideoPath1).ShouldBe(1);
        allItems.Count(i => i.Source?.Path == VideoPath2).ShouldBe(1);
    }

    [Test]
    public async Task Handle_GapFilling_D14_MutationProof()
    {
        // Prova de Mutação D14:
        // Verifica que uma lacuna deliberada entre dois itens de playout é preenchida por itens de fallback.
        // Se a lógica de preenchimento for desligada ou omitida, a asserção que exige que o gap
        // contenha itens de fallback falhará.
        await using TvContext dbContext = _contextFactory.CreateDbContext();

        var fallbackMovie = CreateMovie(FallbackVideo1Path, _libraryPathId, TimeSpan.FromMinutes(30));
        await dbContext.Movies.AddAsync(fallbackMovie);
        await dbContext.SaveChangesAsync();

        var channel = new Channel(Guid.NewGuid())
        {
            Number = "4",
            Name = "Channel 4",
            FFmpegProfileId = _ffmpegProfileId,
            FallbackSlate = new ChannelFallbackSlate
            {
                Mode = FallbackSlateMode.SingleMedia,
                MediaItemId = fallbackMovie.Id,
                IsLoop = true
            }
        };
        await dbContext.Channels.AddAsync(channel);

        var playout = new Playout { Channel = channel, DaysToBuild = 2 };
        await dbContext.Playouts.AddAsync(playout);

        DateTime baseTime = DateTime.UtcNow.Date.AddHours(20);
        var movie1 = CreateMovie(VideoPath1, _libraryPathId, TimeSpan.FromHours(1));
        var movie2 = CreateMovie(VideoPath2, _libraryPathId, TimeSpan.FromHours(1));
        await dbContext.Movies.AddRangeAsync(movie1, movie2);
        await dbContext.SaveChangesAsync();

        var item1 = new PlayoutItem
        {
            Playout = playout,
            MediaItem = movie1,
            MediaItemId = movie1.Id,
            Start = baseTime,
            Finish = baseTime.AddHours(1)
        };

        var item2 = new PlayoutItem
        {
            Playout = playout,
            MediaItem = movie2,
            MediaItemId = movie2.Id,
            Start = baseTime.AddHours(2), // 1 hora de lacuna
            Finish = baseTime.AddHours(3)
        };

        await dbContext.PlayoutItems.AddRangeAsync(item1, item2);
        await dbContext.SaveChangesAsync();

        _fallbackSlateService.GetFallbackMediaItems(Arg.Any<Channel>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new List<MediaItem> { fallbackMovie }));

        await _handler.Handle(new SyncNextPlayout("4"), CancellationToken.None);

        List<Next.Playout> playouts = LoadGeneratedPlayouts("4");
        List<Next.PlayoutItem> allItems = playouts.SelectMany(p => p.Items).OrderBy(i => i.Start).ToList();

        List<Next.PlayoutItem> gapItems = allItems
            .Where(i => i.Start >= item1.FinishOffset && i.Finish <= item2.StartOffset)
            .ToList();

        // A mutação D14: se o preenchimento fosse desligado, gapItems.Count seria 0, falhando aqui.
        gapItems.Count.ShouldBeGreaterThan(0);
        gapItems.All(g => g.Source?.Path == FallbackVideo1Path).ShouldBeTrue();
    }

    private List<Next.Playout> LoadGeneratedPlayouts(string channelNumber)
    {
        string channelFolder = _fileSystem.Path.Combine(FileSystemLayout.NextPlayoutsFolder, channelNumber);
        if (!_fileSystem.Directory.Exists(channelFolder))
        {
            return [];
        }

        var results = new List<Next.Playout>();
        foreach (string subDir in _fileSystem.Directory.GetDirectories(channelFolder))
        {
            if (subDir.EndsWith("current")) continue;

            foreach (string file in _fileSystem.Directory.GetFiles(subDir, "*.json"))
            {
                string json = _fileSystem.File.ReadAllText(file);
                Next.Playout playout = Next.Playout.FromJson(json);
                if (playout != null)
                {
                    results.Add(playout);
                }
            }
        }

        return results;
    }

    private static Movie CreateMovie(string path, LibraryPath libraryPath, TimeSpan duration) =>
        CreateMovie(path, libraryPath.Id, duration);

    private static Movie CreateMovie(string path, int libraryPathId, TimeSpan duration)
    {
        var mediaFile = new MediaFile { Path = path, PathHash = $"hash-{Guid.NewGuid()}" };
        var mediaVersion = new MediaVersion
        {
            Duration = duration,
            Width = 1920,
            Height = 1080,
            RFrameRate = "30/1",
            MediaFiles = [mediaFile],
            Streams =
            [
                new MediaStream { MediaStreamKind = MediaStreamKind.Video, Index = 0, Codec = "h264" },
                new MediaStream { MediaStreamKind = MediaStreamKind.Audio, Index = 1, Codec = "aac", Channels = 2 }
            ]
        };

        return new Movie
        {
            LibraryPathId = libraryPathId,
            MediaVersions = [mediaVersion],
            MovieMetadata = [new MovieMetadata { Title = $"Movie {path}" }]
        };
    }

    private static Image CreateImage(string path, int libraryPathId)
    {
        var mediaFile = new MediaFile { Path = path, PathHash = $"hash-{Guid.NewGuid()}" };
        var mediaVersion = new MediaVersion
        {
            Width = 1920,
            Height = 1080,
            MediaFiles = [mediaFile],
            Streams =
            [
                new MediaStream { MediaStreamKind = MediaStreamKind.Video, Index = 0, Codec = "png" }
            ]
        };

        return new Image
        {
            LibraryPathId = libraryPathId,
            MediaVersions = [mediaVersion],
            ImageMetadata = [new ImageMetadata { Title = $"Image {path}", DurationSeconds = 30 }]
        };
    }

    private sealed class TestDbContextFactory(DbContextOptions<TvContext> options) : IDbContextFactory<TvContext>
    {
        public TvContext CreateDbContext() =>
            new(options, NullLoggerFactory.Instance, new SlowQueryInterceptor(NullLogger<SlowQueryInterceptor>.Instance));

        public Task<TvContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }
}
