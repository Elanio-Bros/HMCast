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
using ErsatzTV.Infrastructure.Data.Repositories;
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
            new PlayoutRepository(_contextFactory),
            new ChannelRepository(_contextFactory),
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
        string firstPath = gapItems[0].Source!.Path;
        (firstPath == FallbackVideo1Path || firstPath == FallbackVideo2Path).ShouldBeTrue();
        string secondPath = firstPath == FallbackVideo1Path ? FallbackVideo2Path : FallbackVideo1Path;

        gapItems[0].Source!.Path.ShouldBe(firstPath);
        gapItems[1].Source!.Path.ShouldBe(secondPath);
        gapItems[2].Source!.Path.ShouldBe(firstPath);
        gapItems[3].Source!.Path.ShouldBe(secondPath);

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

    [Test]
    public async Task Handle_ConsolidatedTimeline_SpecificDates_WinsOver_DaysOfWeek_InOverlappingWindow()
    {
        string realFolder = Path.Combine(FileSystemLayout.NextPlayoutsFolder, "10");
        Directory.CreateDirectory(realFolder);

        try
        {
            await using TvContext dbContext = _contextFactory.CreateDbContext();

            var channel = new Channel(Guid.NewGuid())
            {
                Number = "10",
                Name = "Channel 10 Dates vs Weekdays",
                FFmpegProfileId = _ffmpegProfileId
            };
            await dbContext.Channels.AddAsync(channel);

            DateTimeOffset now = DateTimeOffset.Now;
            DateTimeOffset baseDate = new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, now.Offset);
            DateTimeOffset today8 = baseDate.AddHours(8);

            // Playout A: Dias da Semana (Seg-Dom, 08:00 às 13:00) - Nível 2
            var playoutA = new Playout
            {
                Channel = channel,
                DaysToBuild = 2,
                CalendarMode = PlayoutCalendarMode.DiasDaSemana,
                CalendarRules =
                [
                    new PlayoutCalendarRule
                    {
                        DaysOfWeek = CalendarDayOfWeek.All,
                        DailyStartTime = TimeSpan.FromHours(8),
                        DailyEndTime = TimeSpan.FromHours(13)
                    }
                ]
            };

            // Playout B: Datas Específicas com ano (Hoje, 10:00 às 12:00) - Nível 4 (Maior Precedência)
            var playoutB = new Playout
            {
                Channel = channel,
                DaysToBuild = 2,
                CalendarMode = PlayoutCalendarMode.DatasEspecificas,
                CalendarRules =
                [
                    new PlayoutCalendarRule
                    {
                        StartDate = today8.AddHours(2), // 10:00
                        EndDate = today8.AddHours(4)     // 12:00
                    }
                ]
            };

            await dbContext.Playouts.AddRangeAsync(playoutA, playoutB);

            var movieA = CreateMovie(VideoPath1, _libraryPathId, TimeSpan.FromHours(1));
            var movieB = CreateMovie(VideoPath2, _libraryPathId, TimeSpan.FromHours(1));
            await dbContext.Movies.AddRangeAsync(movieA, movieB);
            await dbContext.SaveChangesAsync();

            // Itens de A: 08:00-09:00, 09:00-10:00, 10:00-11:00, 11:00-12:00, 12:00-13:00
            var itemA1 = new PlayoutItem { Playout = playoutA, MediaItem = movieA, MediaItemId = movieA.Id, Start = today8.UtcDateTime, Finish = today8.AddHours(1).UtcDateTime };
            var itemA2 = new PlayoutItem { Playout = playoutA, MediaItem = movieA, MediaItemId = movieA.Id, Start = today8.AddHours(1).UtcDateTime, Finish = today8.AddHours(2).UtcDateTime };
            var itemA3 = new PlayoutItem { Playout = playoutA, MediaItem = movieA, MediaItemId = movieA.Id, Start = today8.AddHours(2).UtcDateTime, Finish = today8.AddHours(3).UtcDateTime };
            var itemA4 = new PlayoutItem { Playout = playoutA, MediaItem = movieA, MediaItemId = movieA.Id, Start = today8.AddHours(3).UtcDateTime, Finish = today8.AddHours(4).UtcDateTime };
            var itemA5 = new PlayoutItem { Playout = playoutA, MediaItem = movieA, MediaItemId = movieA.Id, Start = today8.AddHours(4).UtcDateTime, Finish = today8.AddHours(5).UtcDateTime };

            // Itens de B: 10:00-11:00, 11:00-12:00
            var itemB1 = new PlayoutItem { Playout = playoutB, MediaItem = movieB, MediaItemId = movieB.Id, Start = today8.AddHours(2).UtcDateTime, Finish = today8.AddHours(3).UtcDateTime };
            var itemB2 = new PlayoutItem { Playout = playoutB, MediaItem = movieB, MediaItemId = movieB.Id, Start = today8.AddHours(3).UtcDateTime, Finish = today8.AddHours(4).UtcDateTime };

            await dbContext.PlayoutItems.AddRangeAsync(itemA1, itemA2, itemA3, itemA4, itemA5, itemB1, itemB2);
            await dbContext.SaveChangesAsync();

            await _handler.Handle(new SyncNextPlayout("10"), CancellationToken.None);

            List<Next.Playout> playouts = LoadGeneratedPlayouts("10");
            playouts.ShouldNotBeEmpty();

            List<Next.PlayoutItem> allItems = playouts.SelectMany(p => p.Items).OrderBy(i => i.Start).ToList();

            // 1. Entre 08:00 e 10:00: apenas itens do Playout A (movieA / VideoPath1)
            var morningItems = allItems.Where(i => i.Start >= today8 && i.Finish <= today8.AddHours(2)).ToList();
            morningItems.Count.ShouldBe(2);
            morningItems.All(i => i.Source!.Path == VideoPath1).ShouldBeTrue();

            // 2. Na janela de sobreposição (10:00 às 12:00): Datas específicas VENCE Dias da semana!
            // Exclusivamente itens do Playout B (movieB / VideoPath2)
            var overlapItems = allItems.Where(i => i.Start >= today8.AddHours(2) && i.Finish <= today8.AddHours(4)).ToList();
            overlapItems.Count.ShouldBe(2);
            overlapItems.All(i => i.Source!.Path == VideoPath2).ShouldBeTrue();

            // 3. Após 12:00 (12:00 às 13:00): Playout A retoma (movieA / VideoPath1)
            var afternoonItems = allItems.Where(i => i.Start >= today8.AddHours(4) && i.Finish <= today8.AddHours(5)).ToList();
            afternoonItems.Count.ShouldBe(1);
            afternoonItems[0].Source!.Path.ShouldBe(VideoPath1);

            // 4. Zero colisões: nenhum item de VideoPath1 na janela 10:00 às 12:00
            allItems.Any(i => i.Source!.Path == VideoPath1 && i.Start >= today8.AddHours(2) && i.Finish <= today8.AddHours(4))
                .ShouldBeFalse();
        }
        finally
        {
            if (Directory.Exists(realFolder))
            {
                try { Directory.Delete(realFolder, true); } catch { }
            }
        }
    }

    [Test]
    public async Task Handle_ConsolidatedTimeline_CutAtEnd_TrimsItemAtWindowBoundary()
    {
        string realFolder = Path.Combine(FileSystemLayout.NextPlayoutsFolder, "11");
        Directory.CreateDirectory(realFolder);

        try
        {
            await using TvContext dbContext = _contextFactory.CreateDbContext();

            var channel = new Channel(Guid.NewGuid())
            {
                Number = "11",
                Name = "Channel 11 CutAtEnd",
                FFmpegProfileId = _ffmpegProfileId
            };
            await dbContext.Channels.AddAsync(channel);

            DateTimeOffset now = DateTimeOffset.Now;
            DateTimeOffset baseDate = new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, now.Offset);
            DateTimeOffset today10 = baseDate.AddHours(10);

            // Playout com janela de 30 minutos (10:00 às 10:30) e comportamento CortarNoHorario (CutAtEnd)
            var playout = new Playout
            {
                Channel = channel,
                DaysToBuild = 2,
                CalendarMode = PlayoutCalendarMode.DiasDaSemana,
                WindowEndBehavior = PlayoutWindowEndBehavior.CortarNoHorario,
                CalendarRules =
                [
                    new PlayoutCalendarRule
                    {
                        DaysOfWeek = CalendarDayOfWeek.All,
                        DailyStartTime = TimeSpan.FromHours(10),
                        DailyEndTime = TimeSpan.FromMinutes(10 * 60 + 30) // 10:30
                    }
                ]
            };
            await dbContext.Playouts.AddAsync(playout);

            // Item com duração de 60 minutos (10:00 às 11:00)
            var movie = CreateMovie(VideoPath1, _libraryPathId, TimeSpan.FromHours(1));
            await dbContext.Movies.AddAsync(movie);
            await dbContext.SaveChangesAsync();

            var item = new PlayoutItem
            {
                Playout = playout,
                MediaItem = movie,
                MediaItemId = movie.Id,
                Start = today10.UtcDateTime,
                Finish = today10.AddHours(1).UtcDateTime
            };
            await dbContext.PlayoutItems.AddAsync(item);
            await dbContext.SaveChangesAsync();

            await _handler.Handle(new SyncNextPlayout("11"), CancellationToken.None);

            List<Next.Playout> playouts = LoadGeneratedPlayouts("11");
            playouts.ShouldNotBeEmpty();

            List<Next.PlayoutItem> allItems = playouts.SelectMany(p => p.Items).ToList();
            var trimmedItem = allItems.Single(i => i.Source?.Path == VideoPath1);

            // O item deve ser cortado exatamente às 10:30
            trimmedItem.Start.ShouldBe(today10);
            trimmedItem.Finish.ShouldBe(today10.AddMinutes(30));

            // OutPointMs deve ser 30 minutos (1.800.000 ms)
            trimmedItem.Source!.OutPointMs.ShouldBe(1800000L);
        }
        finally
        {
            if (Directory.Exists(realFolder))
            {
                try { Directory.Delete(realFolder, true); } catch { }
            }
        }
    }

    [Test]
    public async Task Handle_ConsolidatedTimeline_LetFinish_AllowsItemToFinishPastWindowBoundary()
    {
        string realFolder = Path.Combine(FileSystemLayout.NextPlayoutsFolder, "12");
        Directory.CreateDirectory(realFolder);

        try
        {
            await using TvContext dbContext = _contextFactory.CreateDbContext();

            var channel = new Channel(Guid.NewGuid())
            {
                Number = "12",
                Name = "Channel 12 LetFinish",
                FFmpegProfileId = _ffmpegProfileId
            };
            await dbContext.Channels.AddAsync(channel);

            DateTimeOffset now = DateTimeOffset.Now;
            DateTimeOffset baseDate = new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, now.Offset);
            DateTimeOffset today10 = baseDate.AddHours(10);

            // Playout com janela de 30 minutos (10:00 às 10:30) e comportamento TerminarItemAtual (LetFinish)
            var playout = new Playout
            {
                Channel = channel,
                DaysToBuild = 2,
                CalendarMode = PlayoutCalendarMode.DiasDaSemana,
                WindowEndBehavior = PlayoutWindowEndBehavior.TerminarItemAtual,
                CalendarRules =
                [
                    new PlayoutCalendarRule
                    {
                        DaysOfWeek = CalendarDayOfWeek.All,
                        DailyStartTime = TimeSpan.FromHours(10),
                        DailyEndTime = TimeSpan.FromMinutes(10 * 60 + 30) // 10:30
                    }
                ]
            };
            await dbContext.Playouts.AddAsync(playout);

            // Item com duração de 60 minutos (10:00 às 11:00)
            var movie = CreateMovie(VideoPath1, _libraryPathId, TimeSpan.FromHours(1));
            await dbContext.Movies.AddAsync(movie);
            await dbContext.SaveChangesAsync();

            var item = new PlayoutItem
            {
                Playout = playout,
                MediaItem = movie,
                MediaItemId = movie.Id,
                Start = today10.UtcDateTime,
                Finish = today10.AddHours(1).UtcDateTime
            };
            await dbContext.PlayoutItems.AddAsync(item);
            await dbContext.SaveChangesAsync();

            await _handler.Handle(new SyncNextPlayout("12"), CancellationToken.None);

            List<Next.Playout> playouts = LoadGeneratedPlayouts("12");
            playouts.ShouldNotBeEmpty();

            List<Next.PlayoutItem> allItems = playouts.SelectMany(p => p.Items).ToList();
            var fullItem = allItems.Single(i => i.Source?.Path == VideoPath1);

            // O item deve tocar até o seu fim natural de 60 minutos (11:00)
            fullItem.Start.ShouldBe(today10);
            fullItem.Finish.ShouldBe(today10.AddHours(1));
            fullItem.Source!.OutPointMs.ShouldBeNull();
        }
        finally
        {
            if (Directory.Exists(realFolder))
            {
                try { Directory.Delete(realFolder, true); } catch { }
            }
        }
    }

    [Test]
    public async Task Handle_ConsolidatedTimeline_PlayOnceQueue_PlaysBefore_Loop()
    {
        string realFolder = Path.Combine(FileSystemLayout.NextPlayoutsFolder, "13");
        Directory.CreateDirectory(realFolder);

        try
        {
            await using TvContext dbContext = _contextFactory.CreateDbContext();

            var channel = new Channel(Guid.NewGuid())
            {
                Number = "13",
                Name = "Channel 13 PlayOnce Queue",
                FFmpegProfileId = _ffmpegProfileId
            };
            await dbContext.Channels.AddAsync(channel);

            DateTimeOffset now = DateTimeOffset.Now;
            DateTimeOffset baseDate = new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, now.Offset);
            DateTimeOffset today10 = baseDate.AddHours(10);

            // Playout A: PlayOnce (duração 30 min, 10:00 às 10:30)
            var playoutA = new Playout
            {
                Channel = channel,
                DaysToBuild = 2,
                CalendarMode = PlayoutCalendarMode.DiasDaSemana,
                DeliveryMode = PlayoutDeliveryMode.PlayOnce,
                CalendarRules =
                [
                    new PlayoutCalendarRule
                    {
                        DaysOfWeek = CalendarDayOfWeek.All,
                        DailyStartTime = TimeSpan.FromHours(10),
                        DailyEndTime = TimeSpan.FromHours(12)
                    }
                ]
            };

            // Playout B: Loop (10:00 às 12:00)
            var playoutB = new Playout
            {
                Channel = channel,
                DaysToBuild = 2,
                CalendarMode = PlayoutCalendarMode.DiasDaSemana,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                CalendarRules =
                [
                    new PlayoutCalendarRule
                    {
                        DaysOfWeek = CalendarDayOfWeek.All,
                        DailyStartTime = TimeSpan.FromHours(10),
                        DailyEndTime = TimeSpan.FromHours(12)
                    }
                ]
            };

            await dbContext.Playouts.AddRangeAsync(playoutA, playoutB);

            var movieA = CreateMovie(VideoPath1, _libraryPathId, TimeSpan.FromMinutes(30));
            var movieB = CreateMovie(VideoPath2, _libraryPathId, TimeSpan.FromMinutes(30));
            await dbContext.Movies.AddRangeAsync(movieA, movieB);
            await dbContext.SaveChangesAsync();

            // Playout A (PlayOnce) termina às 10:30
            var itemA = new PlayoutItem
            {
                Playout = playoutA,
                MediaItem = movieA,
                MediaItemId = movieA.Id,
                Start = today10.UtcDateTime,
                Finish = today10.AddMinutes(30).UtcDateTime
            };

            // Playout B (Loop) tem itens de 10:00 a 11:00
            var itemB1 = new PlayoutItem
            {
                Playout = playoutB,
                MediaItem = movieB,
                MediaItemId = movieB.Id,
                Start = today10.UtcDateTime,
                Finish = today10.AddMinutes(30).UtcDateTime
            };
            var itemB2 = new PlayoutItem
            {
                Playout = playoutB,
                MediaItem = movieB,
                MediaItemId = movieB.Id,
                Start = today10.AddMinutes(30).UtcDateTime,
                Finish = today10.AddMinutes(60).UtcDateTime
            };

            await dbContext.PlayoutItems.AddRangeAsync(itemA, itemB1, itemB2);
            await dbContext.SaveChangesAsync();

            await _handler.Handle(new SyncNextPlayout("13"), CancellationToken.None);

            List<Next.Playout> playouts = LoadGeneratedPlayouts("13");
            playouts.ShouldNotBeEmpty();

            List<Next.PlayoutItem> allItems = playouts.SelectMany(p => p.Items).OrderBy(i => i.Start).ToList();

            // Primeiro item: PlayOnce (movieA / VideoPath1) das 10:00 às 10:30
            allItems[0].Source!.Path.ShouldBe(VideoPath1);
            allItems[0].Start.ShouldBe(today10);
            allItems[0].Finish.ShouldBe(today10.AddMinutes(30));

            // Segundo item: Loop assume após o PlayOnce (movieB / VideoPath2) das 10:30 às 11:00
            allItems[1].Source!.Path.ShouldBe(VideoPath2);
            allItems[1].Start.ShouldBe(today10.AddMinutes(30));
            allItems[1].Finish.ShouldBe(today10.AddMinutes(60));
        }
        finally
        {
            if (Directory.Exists(realFolder))
            {
                try { Directory.Delete(realFolder, true); } catch { }
            }
        }
    }

    [Test]
    public async Task Handle_ConsolidatedTimeline_GapBetweenWindows_FilledWithFallback()
    {
        string realFolder = Path.Combine(FileSystemLayout.NextPlayoutsFolder, "14");
        Directory.CreateDirectory(realFolder);

        try
        {
            await using TvContext dbContext = _contextFactory.CreateDbContext();

            var fallbackMovie = CreateMovie(FallbackVideo1Path, _libraryPathId, TimeSpan.FromMinutes(30));
            await dbContext.Movies.AddAsync(fallbackMovie);
            await dbContext.SaveChangesAsync();

            var channel = new Channel(Guid.NewGuid())
            {
                Number = "14",
                Name = "Channel 14 Window Gaps",
                FFmpegProfileId = _ffmpegProfileId,
                FallbackSlate = new ChannelFallbackSlate
                {
                    Mode = FallbackSlateMode.SingleMedia,
                    MediaItemId = fallbackMovie.Id,
                    IsLoop = true
                }
            };
            await dbContext.Channels.AddAsync(channel);

            DateTimeOffset now = DateTimeOffset.Now;
            DateTimeOffset baseDate = new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, now.Offset);
            DateTimeOffset today8 = baseDate.AddHours(8);

            // Playout A: Janela 08:00 às 10:00
            var playoutA = new Playout
            {
                Channel = channel,
                DaysToBuild = 2,
                CalendarMode = PlayoutCalendarMode.DiasDaSemana,
                CalendarRules =
                [
                    new PlayoutCalendarRule
                    {
                        DaysOfWeek = CalendarDayOfWeek.All,
                        DailyStartTime = TimeSpan.FromHours(8),
                        DailyEndTime = TimeSpan.FromHours(10)
                    }
                ]
            };

            // Playout B: Janela 12:00 às 14:00 (Lacuna de 2 horas entre 10:00 e 12:00!)
            var playoutB = new Playout
            {
                Channel = channel,
                DaysToBuild = 2,
                CalendarMode = PlayoutCalendarMode.DiasDaSemana,
                CalendarRules =
                [
                    new PlayoutCalendarRule
                    {
                        DaysOfWeek = CalendarDayOfWeek.All,
                        DailyStartTime = TimeSpan.FromHours(12),
                        DailyEndTime = TimeSpan.FromHours(14)
                    }
                ]
            };

            await dbContext.Playouts.AddRangeAsync(playoutA, playoutB);

            var movieA = CreateMovie(VideoPath1, _libraryPathId, TimeSpan.FromHours(2));
            var movieB = CreateMovie(VideoPath2, _libraryPathId, TimeSpan.FromHours(2));
            await dbContext.Movies.AddRangeAsync(movieA, movieB);
            await dbContext.SaveChangesAsync();

            var itemA = new PlayoutItem
            {
                Playout = playoutA,
                MediaItem = movieA,
                MediaItemId = movieA.Id,
                Start = today8.UtcDateTime,
                Finish = today8.AddHours(2).UtcDateTime // 08:00 a 10:00
            };

            var itemB = new PlayoutItem
            {
                Playout = playoutB,
                MediaItem = movieB,
                MediaItemId = movieB.Id,
                Start = today8.AddHours(4).UtcDateTime, // 12:00
                Finish = today8.AddHours(6).UtcDateTime // 14:00
            };

            await dbContext.PlayoutItems.AddRangeAsync(itemA, itemB);
            await dbContext.SaveChangesAsync();

            _fallbackSlateService.GetFallbackMediaItems(Arg.Any<Channel>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new List<MediaItem> { fallbackMovie }));

            await _handler.Handle(new SyncNextPlayout("14"), CancellationToken.None);

            List<Next.Playout> playouts = LoadGeneratedPlayouts("14");
            playouts.ShouldNotBeEmpty();

            List<Next.PlayoutItem> allItems = playouts.SelectMany(p => p.Items).OrderBy(i => i.Start).ToList();

            // A lacuna entre 10:00 e 12:00 (2 horas) deve conter exatamente 4 fatias de fallback de 30 min
            List<Next.PlayoutItem> gapItems = allItems
                .Where(i => i.Start >= today8.AddHours(2) && i.Finish <= today8.AddHours(4))
                .ToList();

            gapItems.Count.ShouldBe(4);
            gapItems.All(g => g.Source?.Path == FallbackVideo1Path).ShouldBeTrue();
            gapItems[0].Start.ShouldBe(today8.AddHours(2));
            gapItems[3].Finish.ShouldBe(today8.AddHours(4));
        }
        finally
        {
            if (Directory.Exists(realFolder))
            {
                try { Directory.Delete(realFolder, true); } catch { }
            }
        }
    }

    [Test]
    public async Task Handle_ItemWithMissingLocalFile_WithFallback_ReplacesWithFallbackSlate()
    {
        string realFolder = Path.Combine(FileSystemLayout.NextPlayoutsFolder, "18");
        Directory.CreateDirectory(realFolder);

        try
        {
            await using TvContext dbContext = _contextFactory.CreateDbContext();

            var fallbackMovie = CreateMovie(FallbackVideo1Path, _libraryPathId, TimeSpan.FromMinutes(30));
            await dbContext.Movies.AddAsync(fallbackMovie);
            await dbContext.SaveChangesAsync();

            var channel = new Channel(Guid.NewGuid())
            {
                Number = "18",
                Name = "Channel 18 Missing File With Fallback",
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

            DateTime baseTime = DateTime.UtcNow.Date.AddHours(14);
            const string missingPath = "/media/deleted_video_t12_18.mp4";
            var movieMissing = CreateMovie(missingPath, _libraryPathId, TimeSpan.FromHours(1));
            await dbContext.Movies.AddAsync(movieMissing);
            await dbContext.SaveChangesAsync();

            var itemMissing = new PlayoutItem
            {
                Playout = playout,
                MediaItem = movieMissing,
                MediaItemId = movieMissing.Id,
                Start = baseTime,
                Finish = baseTime.AddHours(1)
            };
            await dbContext.PlayoutItems.AddAsync(itemMissing);
            await dbContext.SaveChangesAsync();

            _fallbackSlateService.GetFallbackMediaItems(Arg.Any<Channel>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new List<MediaItem> { fallbackMovie }));

            await _handler.Handle(new SyncNextPlayout("18"), CancellationToken.None);

            List<Next.Playout> playouts = LoadGeneratedPlayouts("18");
            playouts.ShouldNotBeEmpty();

            List<Next.PlayoutItem> allItems = playouts.SelectMany(p => p.Items).OrderBy(i => i.Start).ToList();

            // O arquivo ausente NUNCA deve constar no playout gerado
            allItems.Any(i => i.Source?.Path == missingPath).ShouldBeFalse();

            // O intervalo do item ausente (14:00 às 15:00) deve ser totalmente coberto pelo fallback slate (2 fatias de 30 min)
            List<Next.PlayoutItem> replacedItems = allItems
                .Where(i => i.Start >= baseTime && i.Finish <= baseTime.AddHours(1))
                .ToList();

            replacedItems.Count.ShouldBe(2);
            replacedItems.All(i => i.Source?.Path == FallbackVideo1Path).ShouldBeTrue();
        }
        finally
        {
            if (Directory.Exists(realFolder))
            {
                try { Directory.Delete(realFolder, true); } catch { }
            }
        }
    }

    [Test]
    public async Task Handle_ItemWithMissingLocalFile_WithoutFallback_DiscardsItemForCleanBlackScreen()
    {
        string realFolder = Path.Combine(FileSystemLayout.NextPlayoutsFolder, "19");
        Directory.CreateDirectory(realFolder);

        try
        {
            await using TvContext dbContext = _contextFactory.CreateDbContext();

            var channel = new Channel(Guid.NewGuid())
            {
                Number = "19",
                Name = "Channel 19 Missing File Without Fallback",
                FFmpegProfileId = _ffmpegProfileId,
                FallbackSlate = null
            };
            await dbContext.Channels.AddAsync(channel);

            var playout = new Playout { Channel = channel, DaysToBuild = 2 };
            await dbContext.Playouts.AddAsync(playout);

            DateTime baseTime = DateTime.UtcNow.Date.AddHours(16);
            const string missingPath = "/media/deleted_video_no_fallback.mp4";
            var movieMissing = CreateMovie(missingPath, _libraryPathId, TimeSpan.FromHours(1));
            await dbContext.Movies.AddAsync(movieMissing);
            await dbContext.SaveChangesAsync();

            var itemMissing = new PlayoutItem
            {
                Playout = playout,
                MediaItem = movieMissing,
                MediaItemId = movieMissing.Id,
                Start = baseTime,
                Finish = baseTime.AddHours(1)
            };
            await dbContext.PlayoutItems.AddAsync(itemMissing);
            await dbContext.SaveChangesAsync();

            _fallbackSlateService.GetFallbackMediaItems(Arg.Any<Channel>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new List<MediaItem>()));

            await _handler.Handle(new SyncNextPlayout("19"), CancellationToken.None);

            List<Next.Playout> playouts = LoadGeneratedPlayouts("19");
            List<Next.PlayoutItem> allItems = playouts.SelectMany(p => p.Items).ToList();

            // Sem fallback, o item ausente é descartado para que o Next entregue tela preta limpa
            allItems.Any(i => i.Source?.Path == missingPath).ShouldBeFalse();
            allItems.ShouldBeEmpty();
        }
        finally
        {
            if (Directory.Exists(realFolder))
            {
                try { Directory.Delete(realFolder, true); } catch { }
            }
        }
    }

    [Test]
    public async Task Handle_MissingLocalFile_D14_MutationProof()
    {
        string realFolder = Path.Combine(FileSystemLayout.NextPlayoutsFolder, "20");
        Directory.CreateDirectory(realFolder);

        try
        {
            await using TvContext dbContext = _contextFactory.CreateDbContext();

            var fallbackMovie = CreateMovie(FallbackVideo1Path, _libraryPathId, TimeSpan.FromMinutes(30));
            await dbContext.Movies.AddAsync(fallbackMovie);
            await dbContext.SaveChangesAsync();

            var channel = new Channel(Guid.NewGuid())
            {
                Number = "20",
                Name = "Channel 20 D14 Mutation Proof",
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

            DateTime baseTime = DateTime.UtcNow.Date.AddHours(10);
            var movieValid = CreateMovie(VideoPath1, _libraryPathId, TimeSpan.FromHours(1));
            const string missingPath = "/media/missing_d14_mutation.mp4";
            var movieMissing = CreateMovie(missingPath, _libraryPathId, TimeSpan.FromHours(1));
            await dbContext.Movies.AddRangeAsync(movieValid, movieMissing);
            await dbContext.SaveChangesAsync();

            var itemValid = new PlayoutItem
            {
                Playout = playout,
                MediaItem = movieValid,
                MediaItemId = movieValid.Id,
                Start = baseTime,
                Finish = baseTime.AddHours(1)
            };

            var itemMissing = new PlayoutItem
            {
                Playout = playout,
                MediaItem = movieMissing,
                MediaItemId = movieMissing.Id,
                Start = baseTime.AddHours(1),
                Finish = baseTime.AddHours(2)
            };

            await dbContext.PlayoutItems.AddRangeAsync(itemValid, itemMissing);
            await dbContext.SaveChangesAsync();

            _fallbackSlateService.GetFallbackMediaItems(Arg.Any<Channel>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new List<MediaItem> { fallbackMovie }));

            await _handler.Handle(new SyncNextPlayout("20"), CancellationToken.None);

            List<Next.Playout> playouts = LoadGeneratedPlayouts("20");
            playouts.ShouldNotBeEmpty();

            List<Next.PlayoutItem> allItems = playouts.SelectMany(p => p.Items).OrderBy(i => i.Start).ToList();

            // Mutação D14: desativando a substituição de arquivo ausente, missingPath apareceria ou o intervalo ficaria sem fallback
            allItems.Any(i => i.Source?.Path == missingPath).ShouldBeFalse();

            List<Next.PlayoutItem> missingIntervalItems = allItems
                .Where(i => i.Start >= baseTime.AddHours(1) && i.Finish <= baseTime.AddHours(2))
                .ToList();

            missingIntervalItems.Count.ShouldBeGreaterThan(0);
            missingIntervalItems.All(i => i.Source?.Path == FallbackVideo1Path).ShouldBeTrue();
        }
        finally
        {
            if (Directory.Exists(realFolder))
            {
                try { Directory.Delete(realFolder, true); } catch { }
            }
        }
    }

    [Test]
    public async Task Handle_ChannelWithoutPlayout_WithFallback_FillsRangeWithFallback()
    {
        string realFolder = Path.Combine(FileSystemLayout.NextPlayoutsFolder, "21");
        Directory.CreateDirectory(realFolder);

        try
        {
            await using TvContext dbContext = _contextFactory.CreateDbContext();

            var fallbackMovie = CreateMovie(FallbackVideo1Path, _libraryPathId, TimeSpan.FromMinutes(30));
            await dbContext.Movies.AddAsync(fallbackMovie);
            await dbContext.SaveChangesAsync();

            var channel = new Channel(Guid.NewGuid())
            {
                Number = "21",
                Name = "Channel 21 No Playout With Fallback",
                FFmpegProfileId = _ffmpegProfileId,
                FallbackSlate = new ChannelFallbackSlate
                {
                    Mode = FallbackSlateMode.SingleMedia,
                    MediaItemId = fallbackMovie.Id,
                    IsLoop = true
                }
            };
            await dbContext.Channels.AddAsync(channel);
            await dbContext.SaveChangesAsync();

            _fallbackSlateService.GetFallbackMediaItems(Arg.Any<Channel>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new List<MediaItem> { fallbackMovie }));

            await _handler.Handle(new SyncNextPlayout("21"), CancellationToken.None);

            List<Next.Playout> playouts = LoadGeneratedPlayouts("21");
            playouts.ShouldNotBeEmpty();

            List<Next.PlayoutItem> allItems = playouts.SelectMany(p => p.Items).ToList();
            allItems.Count.ShouldBeGreaterThan(0);
            allItems.All(i => i.Source?.Path == FallbackVideo1Path).ShouldBeTrue();
        }
        finally
        {
            if (Directory.Exists(realFolder))
            {
                try { Directory.Delete(realFolder, true); } catch { }
            }
        }
    }

    [Test]
    public async Task Handle_ChannelWithoutPlayout_WithoutFallback_ProducesEmptyPlayout_WithFallbackShowErrorFalse()
    {
        string realFolder = Path.Combine(FileSystemLayout.NextPlayoutsFolder, "22");
        Directory.CreateDirectory(realFolder);

        try
        {
            await using TvContext dbContext = _contextFactory.CreateDbContext();

            var channel = new Channel(Guid.NewGuid())
            {
                Number = "22",
                Name = "Channel 22 No Playout No Fallback",
                FFmpegProfileId = _ffmpegProfileId,
                FallbackSlate = null
            };
            await dbContext.Channels.AddAsync(channel);
            await dbContext.SaveChangesAsync();

            _fallbackSlateService.GetFallbackMediaItems(Arg.Any<Channel>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new List<MediaItem>()));

            await _handler.Handle(new SyncNextPlayout("22"), CancellationToken.None);

            List<Next.Playout> playouts = LoadGeneratedPlayouts("22");
            playouts.ShouldBeEmpty();
        }
        finally
        {
            if (Directory.Exists(realFolder))
            {
                try { Directory.Delete(realFolder, true); } catch { }
            }
        }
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
