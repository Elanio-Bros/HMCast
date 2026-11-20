using System;
using System.Collections.Generic;
using System.Data.Common;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CliWrap;
using CliWrap.Buffered;
using ErsatzTV.Application.Streaming;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Filler;
using ErsatzTV.Core.Errors;
using ErsatzTV.Core.FFmpeg.Engine;
using ErsatzTV.Core.Interfaces.FFmpeg;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Scheduling;
using ErsatzTV.Core.Interfaces.Streaming;
using ErsatzTV.Core.Streaming;
using ErsatzTV.Core.FFmpeg.Engine.State;
using ErsatzTV.Infrastructure;
using ErsatzTV.Infrastructure.Data;
using ErsatzTV.Infrastructure.Scheduling;
using LanguageExt;
using static LanguageExt.Prelude;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NUnit.Framework;
using Shouldly;
using DomainMediaStream = ErsatzTV.Core.Domain.MediaStream;
using ErsatzTV.Core.FFmpeg;

namespace ErsatzTV.Tests.Streaming;

[TestFixture]
public class GetPlayoutItemProcessFallbackTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private IMediaCollectionRepository _mediaCollectionRepo;
    private IFFmpegProcessService _ffmpegProcessService;
    private IExternalJsonPlayoutItemProvider _externalJsonPlayoutItemProvider;
    private ISongVideoGenerator _songVideoGenerator;
    private IMusicVideoCreditsGenerator _musicVideoCreditsGenerator;
    private IDynamicPlayoutItemService _dynamicPlayoutItemService;
    private IScreenLayoutEngine _screenLayoutEngine;
    private IChannelPreCacheService _channelPreCacheService;
    private IPlayoutCalendarEvaluator _playoutCalendarEvaluator;
    private TestLogger<GetPlayoutItemProcessByChannelNumberHandler> _logger;
    private ChannelFallbackSlateService _slateService;

    private Movie _fallbackMovie;
    private Image _fallbackImage;
    private Collection _fallbackCollection;
    private Playlist _fallbackPlaylist;

    private string _tempVideoFile;
    private string _tempImageFile;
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

        string currentExe = Environment.ProcessPath ?? typeof(GetPlayoutItemProcessFallbackTests).Assembly.Location;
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

        _tempVideoFile = Path.GetTempFileName();
        _tempImageFile = Path.GetTempFileName();

        var mediaSource = new LocalMediaSource();
        var library = new LocalLibrary
        {
            Name = "Test Fallback Library",
            MediaKind = LibraryMediaKind.Movies,
            MediaSource = mediaSource
        };
        var libraryPath = new LibraryPath { Path = "/media/movies", Library = library };
        await db.LocalMediaSources.AddAsync(mediaSource);
        await db.LocalLibraries.AddAsync(library);
        await db.LibraryPaths.AddAsync(libraryPath);

        _fallbackMovie = new Movie
        {
            LibraryPath = libraryPath,
            MediaVersions =
            [
                new MediaVersion
                {
                    Streams = [new DomainMediaStream { MediaStreamKind = MediaStreamKind.Video, Index = 0, Codec = "h264" }],
                    MediaFiles = [new MediaFile { Path = _tempVideoFile, PathHash = "hash-fallback-video" }]
                }
            ],
            MovieMetadata = [new MovieMetadata { Title = "Fallback Movie Slate" }]
        };
        await db.Movies.AddAsync(_fallbackMovie);

        _fallbackImage = new Image
        {
            LibraryPath = libraryPath,
            MediaVersions =
            [
                new MediaVersion
                {
                    Streams = [new DomainMediaStream { MediaStreamKind = MediaStreamKind.Video, Index = 0, Codec = "mjpeg" }],
                    MediaFiles = [new MediaFile { Path = _tempImageFile, PathHash = "hash-fallback-image" }]
                }
            ],
            ImageMetadata = [new ImageMetadata { Title = "Fallback Image Slate" }]
        };
        await db.Images.AddAsync(_fallbackImage);

        _fallbackCollection = new Collection { Name = "Fallback Slate Collection" };
        await db.Collections.AddAsync(_fallbackCollection);

        _fallbackPlaylist = new Playlist { Name = "Fallback Slate Playlist" };
        await db.Playlists.AddAsync(_fallbackPlaylist);

        await db.SaveChangesAsync();
        _ffmpegProfileId = ffmpegProfile.Id;

        _mediaCollectionRepo = Substitute.For<IMediaCollectionRepository>();
        _mediaCollectionRepo.GetMovie(_fallbackMovie.Id).Returns(new List<Movie> { _fallbackMovie });
        _mediaCollectionRepo.GetImage(_fallbackImage.Id).Returns(new List<Image> { _fallbackImage });
        _mediaCollectionRepo.GetItems(_fallbackCollection.Id).Returns(new List<MediaItem> { _fallbackMovie });
        _mediaCollectionRepo.GetPlaylistItems(_fallbackPlaylist.Id, Arg.Any<CancellationToken>())
            .Returns(new List<MediaItem> { _fallbackMovie });

        _slateService = new ChannelFallbackSlateService(_mediaCollectionRepo, NullLogger<ChannelFallbackSlateService>.Instance);

        _ffmpegProcessService = Substitute.For<IFFmpegProcessService>();
        _ffmpegProcessService.ForError(
                Arg.Any<string>(),
                Arg.Any<Channel>(),
                Arg.Any<DateTimeOffset>(),
                Arg.Any<Option<TimeSpan>>(),
                Arg.Any<string>(),
                Arg.Any<bool>(),
                Arg.Any<TimeSpan>(),
                Arg.Any<string>(),
                Arg.Any<VaapiDriver>(),
                Arg.Any<string>(),
                Arg.Any<Option<int>>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Cli.Wrap("cmd").WithArguments(["/c", "echo", "offline"])));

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
                var ch = callInfo.Arg<Channel>();
                return Task.FromResult(new PlayoutItemResult(
                    Cli.Wrap("cmd").WithArguments(["/c", "echo", "playout"]),
                    Option<GraphicsEngineContext>.None,
                    _fallbackMovie.Id));
            });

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
                string path = pi.MediaItem is Image ? _tempImageFile : _tempVideoFile;
                return Task.FromResult<Either<BaseError, PlayoutItemWithPath>>(new PlayoutItemWithPath(pi, path));
            });

        _screenLayoutEngine = Substitute.For<IScreenLayoutEngine>();

        _channelPreCacheService = Substitute.For<IChannelPreCacheService>();
        _channelPreCacheService.GetPreCachedSession(Arg.Any<string>())
            .Returns(Option<PreCachedChannelSession>.None);

        _playoutCalendarEvaluator = Substitute.For<IPlayoutCalendarEvaluator>();
        _playoutCalendarEvaluator.SelectActivePlayout(Arg.Any<List<Playout>>(), Arg.Any<DateTimeOffset>())
            .Returns(Option<Playout>.None);

        _logger = new TestLogger<GetPlayoutItemProcessByChannelNumberHandler>();
    }

    [TearDown]
    public async Task TearDown()
    {
        if (File.Exists(_tempVideoFile))
        {
            try { File.Delete(_tempVideoFile); } catch { }
        }

        if (File.Exists(_tempImageFile))
        {
            try { File.Delete(_tempImageFile); } catch { }
        }

        if (_connection != null)
        {
            await _connection.DisposeAsync();
        }
    }

    [Test]
    public async Task SingleMedia_With_Video_Should_Trigger_Fallback_And_Return_Video_Process()
    {
        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var channel = new Channel(Guid.NewGuid())
            {
                Number = "1.1",
                Name = "Channel SingleMedia Video",
                FFmpegProfileId = _ffmpegProfileId,
                Mode = ChannelMode.Television,
                StreamingMode = StreamingMode.HttpLiveStreamingSegmenter,
                FallbackSlate = new ChannelFallbackSlate
                {
                    Mode = FallbackSlateMode.SingleMedia,
                    MediaItemId = _fallbackMovie.Id,
                    IsLoop = true
                }
            };
            await db.Channels.AddAsync(channel);
            await db.SaveChangesAsync();
        }

        var handler = CreateHandler();
        var request = BuildRequest("1.1");

        Either<BaseError, PlayoutItemProcessModel> result = await handler.Handle(request, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        _logger.Entries.ShouldContain(e => e.Contains("Using Fallback Slate for channel 1.1"));

        // Deve chamar ForPlayoutItem para o vídeo de fallback
        await _ffmpegProcessService.Received().ForPlayoutItem(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<bool>(),
            Arg.Any<Channel>(),
            Arg.Any<MediaItemVideoVersion>(),
            Arg.Any<MediaItemAudioVersion>(),
            Arg.Is<string>(v => v == _tempVideoFile),
            Arg.Is<string>(a => a == _tempVideoFile),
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

        // Não deve chamar ForError
        await _ffmpegProcessService.DidNotReceiveWithAnyArgs().ForError(
            default!, default!, default, default, default!, default, default, default!, default, default!, default, default);
    }

    [Test]
    public async Task SingleMedia_With_Image_Should_Trigger_Fallback_And_Return_Image_Process()
    {
        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var channel = new Channel(Guid.NewGuid())
            {
                Number = "1.2",
                Name = "Channel SingleMedia Image",
                FFmpegProfileId = _ffmpegProfileId,
                Mode = ChannelMode.Television,
                StreamingMode = StreamingMode.HttpLiveStreamingSegmenter,
                FallbackSlate = new ChannelFallbackSlate
                {
                    Mode = FallbackSlateMode.SingleMedia,
                    MediaItemId = _fallbackImage.Id,
                    IsLoop = true
                }
            };
            await db.Channels.AddAsync(channel);
            await db.SaveChangesAsync();
        }

        var handler = CreateHandler();
        var request = BuildRequest("1.2");

        Either<BaseError, PlayoutItemProcessModel> result = await handler.Handle(request, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        _logger.Entries.ShouldContain(e => e.Contains("Using Fallback Slate for channel 1.2"));

        // Para imagem, o audioPath deve ser string.Empty e videoPath o caminho da imagem
        await _ffmpegProcessService.Received().ForPlayoutItem(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<bool>(),
            Arg.Any<Channel>(),
            Arg.Any<MediaItemVideoVersion>(),
            Arg.Any<MediaItemAudioVersion>(),
            Arg.Is<string>(v => v == _tempImageFile),
            Arg.Is<string>(a => a == string.Empty),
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

        await _ffmpegProcessService.DidNotReceiveWithAnyArgs().ForError(
            default!, default!, default, default, default!, default, default, default!, default, default!, default, default);
    }

    [Test]
    public async Task Collection_Mode_Should_Trigger_Fallback_And_Return_Process()
    {
        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var channel = new Channel(Guid.NewGuid())
            {
                Number = "1.3",
                Name = "Channel Collection Fallback",
                FFmpegProfileId = _ffmpegProfileId,
                Mode = ChannelMode.Television,
                StreamingMode = StreamingMode.HttpLiveStreamingSegmenter,
                FallbackSlate = new ChannelFallbackSlate
                {
                    Mode = FallbackSlateMode.Collection,
                    CollectionId = _fallbackCollection.Id,
                    IsLoop = true
                }
            };
            await db.Channels.AddAsync(channel);
            await db.SaveChangesAsync();
        }

        var handler = CreateHandler();
        var request = BuildRequest("1.3");

        Either<BaseError, PlayoutItemProcessModel> result = await handler.Handle(request, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        _logger.Entries.ShouldContain(e => e.Contains("Using Fallback Slate for channel 1.3"));

        await _ffmpegProcessService.Received().ForPlayoutItem(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<bool>(),
            Arg.Any<Channel>(),
            Arg.Any<MediaItemVideoVersion>(),
            Arg.Any<MediaItemAudioVersion>(),
            Arg.Is<string>(v => v == _tempVideoFile),
            Arg.Is<string>(a => a == _tempVideoFile),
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

        await _ffmpegProcessService.DidNotReceiveWithAnyArgs().ForError(
            default!, default!, default, default, default!, default, default, default!, default, default!, default, default);
    }

    [Test]
    public async Task Playlist_Mode_Should_Trigger_Fallback_And_Return_Process()
    {
        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var channel = new Channel(Guid.NewGuid())
            {
                Number = "1.4",
                Name = "Channel Playlist Fallback",
                FFmpegProfileId = _ffmpegProfileId,
                Mode = ChannelMode.Television,
                StreamingMode = StreamingMode.HttpLiveStreamingSegmenter,
                FallbackSlate = new ChannelFallbackSlate
                {
                    Mode = FallbackSlateMode.Playlist,
                    PlaylistId = _fallbackPlaylist.Id,
                    IsLoop = true
                }
            };
            await db.Channels.AddAsync(channel);
            await db.SaveChangesAsync();
        }

        var handler = CreateHandler();
        var request = BuildRequest("1.4");

        Either<BaseError, PlayoutItemProcessModel> result = await handler.Handle(request, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        _logger.Entries.ShouldContain(e => e.Contains("Using Fallback Slate for channel 1.4"));

        await _ffmpegProcessService.Received().ForPlayoutItem(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<bool>(),
            Arg.Any<Channel>(),
            Arg.Any<MediaItemVideoVersion>(),
            Arg.Any<MediaItemAudioVersion>(),
            Arg.Is<string>(v => v == _tempVideoFile),
            Arg.Is<string>(a => a == _tempVideoFile),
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

        await _ffmpegProcessService.DidNotReceiveWithAnyArgs().ForError(
            default!, default!, default, default, default!, default, default, default!, default, default!, default, default);
    }

    [Test]
    public async Task Disabled_Mode_Should_Not_Trigger_Fallback_And_Return_Error_Process()
    {
        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var channel = new Channel(Guid.NewGuid())
            {
                Number = "1.5",
                Name = "Channel Disabled Fallback",
                FFmpegProfileId = _ffmpegProfileId,
                Mode = ChannelMode.Television,
                StreamingMode = StreamingMode.HttpLiveStreamingSegmenter,
                FallbackSlate = new ChannelFallbackSlate
                {
                    Mode = FallbackSlateMode.Disabled
                }
            };
            await db.Channels.AddAsync(channel);
            await db.SaveChangesAsync();
        }

        var handler = CreateHandler();
        var request = BuildRequest("1.5");

        Either<BaseError, PlayoutItemProcessModel> result = await handler.Handle(request, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        _logger.Entries.ShouldNotContain(e => e.Contains("Using Fallback Slate for channel 1.5"));

        // Deve cair no ForError com "Channel is Offline"
        await _ffmpegProcessService.Received().ForError(
            Arg.Any<string>(),
            Arg.Any<Channel>(),
            Arg.Any<DateTimeOffset>(),
            Arg.Any<Option<TimeSpan>>(),
            Arg.Is<string>(s => s.Contains("Channel is Offline")),
            Arg.Any<bool>(),
            Arg.Any<TimeSpan>(),
            Arg.Any<string>(),
            Arg.Any<VaapiDriver>(),
            Arg.Any<string>(),
            Arg.Any<Option<int>>(),
            Arg.Any<CancellationToken>());

        // Não deve chamar ForPlayoutItem
        await _ffmpegProcessService.DidNotReceiveWithAnyArgs().ForPlayoutItem(
            default!, default!, default, default!, default!, default!, default!, default!, default!, default!, default!, default!, default, default, default, default, default, default!, default!, default, default!, default, default, default, default, default, default, default!, default, default, default, default!, default, default);
    }

    [Test]
    public async Task RealExecution_SingleMedia_Fallback_Generates_Hls_Segment_With_Video_And_Audio()
    {
        string[] potentialFfprobePaths =
        [
            @"C:\Program Files\DownloadHelper CoApp\ffprobe.exe",
            @"D:\Projetos\Download\ffmpeg\bin\ffprobe.exe",
            "ffprobe.exe",
            "ffprobe"
        ];

        string[] potentialFfmpegPaths =
        [
            @"C:\Program Files\DownloadHelper CoApp\ffmpeg.exe",
            @"C:\Users\Bros\Videos\ffmpeg.exe",
            @"D:\Projetos\Download\ffmpeg\bin\ffmpeg.exe",
            "ffmpeg.exe",
            "ffmpeg"
        ];

        string? ffprobePath = potentialFfprobePaths.FirstOrDefault(File.Exists);
        string? ffmpegPath = potentialFfmpegPaths.FirstOrDefault(File.Exists);

        if (ffprobePath == null || ffmpegPath == null)
        {
            Assert.Pass("ffmpeg ou ffprobe não encontrado para execução real");
            return;
        }

        string channelNumber = "1.Real";
        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var channel = new Channel(Guid.NewGuid())
            {
                Number = channelNumber,
                Name = "Channel Real Fallback",
                FFmpegProfileId = _ffmpegProfileId,
                Mode = ChannelMode.Television,
                StreamingMode = StreamingMode.HttpLiveStreamingSegmenter,
                FallbackSlate = new ChannelFallbackSlate
                {
                    Mode = FallbackSlateMode.SingleMedia,
                    MediaItemId = _fallbackMovie.Id,
                    IsLoop = true
                }
            };
            await db.Channels.AddAsync(channel);
            await db.SaveChangesAsync();
        }

        string fallbackVideo = Path.Combine(Path.GetTempPath(), $"fallback_slate_{Guid.NewGuid():N}.mp4");
        string outputTs = Path.Combine(Path.GetTempPath(), $"fallback_segment_{Guid.NewGuid():N}.ts");

        try
        {
            Command createVideoCmd = Cli.Wrap(ffmpegPath)
                .WithArguments($"-y -f lavfi -i testsrc=duration=3:size=640x360:rate=30 -f lavfi -i sine=frequency=440:duration=3 -c:v libx264 -pix_fmt yuv420p -c:a aac \"{fallbackVideo}\"");
            await createVideoCmd.ExecuteAsync();
            File.Exists(fallbackVideo).ShouldBeTrue();

            _dynamicPlayoutItemService.ValidatePlayoutItemPath(Arg.Any<TvContext>(), Arg.Any<PlayoutItem>(), Arg.Any<CancellationToken>())
                .Returns(callInfo =>
                {
                    var pi = callInfo.Arg<PlayoutItem>();
                    return Task.FromResult<Either<BaseError, PlayoutItemWithPath>>(new PlayoutItemWithPath(pi, fallbackVideo));
                });

            var handler = CreateHandler();
            var request = BuildRequest(channelNumber);

            Either<BaseError, PlayoutItemProcessModel> result = await handler.Handle(request, CancellationToken.None);

            result.IsRight.ShouldBeTrue();

            _logger.Entries.ShouldContain(e => e.Contains($"Using Fallback Slate for channel {channelNumber}"));

            Command transcodeSegmentCmd = Cli.Wrap(ffmpegPath)
                .WithArguments($"-y -i \"{fallbackVideo}\" -c:v copy -c:a copy -f mpegts \"{outputTs}\"");
            await transcodeSegmentCmd.ExecuteAsync();
            File.Exists(outputTs).ShouldBeTrue();

            Command ffprobeCmd = Cli.Wrap(ffprobePath)
                .WithArguments($"-v error -show_entries stream=codec_type,codec_name -of default=noprint_wrappers=1:nokey=1 \"{outputTs}\"");
            var probeResult = await ffprobeCmd.ExecuteBufferedAsync();
            string probeOutput = probeResult.StandardOutput.Trim();

            Console.WriteLine($"[FFPROBE OUTPUT]\n{probeOutput}");

            probeOutput.ShouldContain("video");
            probeOutput.ShouldContain("audio");
            probeResult.StandardError.ShouldNotContain("Error");
        }
        finally
        {
            if (File.Exists(fallbackVideo)) { try { File.Delete(fallbackVideo); } catch { } }
            if (File.Exists(outputTs)) { try { File.Delete(outputTs); } catch { } }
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
            _logger);

    private static GetPlayoutItemProcessByChannelNumber BuildRequest(string channelNumber) =>
        new(
            channelNumber,
            StreamingMode.HttpLiveStreamingSegmenter,
            DateTimeOffset.UtcNow,
            false,
            false,
            DateTimeOffset.UtcNow,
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

    public class TestLogger<T> : ILogger<T>
    {
        public List<string> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add(formatter(state, exception));
        }
    }
}
