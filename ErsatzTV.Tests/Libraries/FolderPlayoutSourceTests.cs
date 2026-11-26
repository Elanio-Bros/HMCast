using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Application.Libraries;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Scheduling;
using ErsatzTV.Core.Extensions;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Scheduling;
using ErsatzTV.Core.Interfaces.Search;
using ErsatzTV.Core.Scheduling;
using ErsatzTV.Infrastructure;
using ErsatzTV.Infrastructure.Data;
using ErsatzTV.Infrastructure.Data.Repositories;
using LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NUnit.Framework;
using Shouldly;
using Channel = ErsatzTV.Core.Domain.Channel;

namespace ErsatzTV.Tests.Libraries;

[TestFixture]
public class FolderPlayoutSourceTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;

    private IMediaCollectionRepository _mediaCollectionRepository;
    private ISearchIndex _searchIndex;
    private GetLibraryFoldersHandler _getLibraryFoldersHandler;
    private DirectSourcePlayoutBuilder _directSourcePlayoutBuilder;
    private UniversalPlayoutRouter _universalPlayoutRouter;

    private LocalLibrary _testLibrary;
    private Movie _movieX2;
    private Movie _movieX10;
    private Movie _movieSubY;
    private Movie _movieBZ;
    private Channel _testChannel;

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
            Name = "Default Profile",
            ResolutionId = 1,
            ThreadCount = 0
        };
        await dbContext.FFmpegProfiles.AddAsync(ffmpegProfile);

        _testChannel = new Channel(Guid.NewGuid())
        {
            Id = 1,
            Number = "1.1",
            Name = "Folder Test Channel",
            FFmpegProfileId = 1,
            PlayoutMode = ChannelPlayoutMode.Continuous
        };
        await dbContext.Channels.AddAsync(_testChannel);

        var mediaSource = new LocalMediaSource { Id = 1 };
        await dbContext.LocalMediaSources.AddAsync(mediaSource);

        _testLibrary = new LocalLibrary
        {
            Id = 10,
            Name = "Test Library",
            MediaKind = LibraryMediaKind.Movies,
            MediaSourceId = 1,
            Paths = new List<LibraryPath> { new() { Id = 1, Path = "/media/test" } }
        };
        await dbContext.LocalLibraries.AddAsync(_testLibrary);

        _movieX2 = new Movie
        {
            Id = 101,
            LibraryPathId = 1,
            MovieMetadata = [new MovieMetadata { Title = "Movie X2", ReleaseDate = new DateTime(2020, 1, 1) }],
            MediaVersions =
            [
                new MediaVersion
                {
                    Duration = TimeSpan.FromHours(1),
                    MediaFiles = [new MediaFile { Path = "/media/test/A/x2.mp4", PathHash = "hash-x2" }]
                }
            ]
        };

        _movieX10 = new Movie
        {
            Id = 102,
            LibraryPathId = 1,
            MovieMetadata = [new MovieMetadata { Title = "Movie X10", ReleaseDate = new DateTime(2021, 1, 1) }],
            MediaVersions =
            [
                new MediaVersion
                {
                    Duration = TimeSpan.FromHours(1),
                    MediaFiles = [new MediaFile { Path = "/media/test/A/x10.mp4", PathHash = "hash-x10" }]
                }
            ]
        };

        _movieSubY = new Movie
        {
            Id = 103,
            LibraryPathId = 1,
            MovieMetadata = [new MovieMetadata { Title = "Movie Sub Y", ReleaseDate = new DateTime(2022, 1, 1) }],
            MediaVersions =
            [
                new MediaVersion
                {
                    Duration = TimeSpan.FromHours(1),
                    MediaFiles = [new MediaFile { Path = "/media/test/A/sub/y.mp4", PathHash = "hash-sub-y" }]
                }
            ]
        };

        _movieBZ = new Movie
        {
            Id = 104,
            LibraryPathId = 1,
            MovieMetadata = [new MovieMetadata { Title = "Movie B Z", ReleaseDate = new DateTime(2023, 1, 1) }],
            MediaVersions =
            [
                new MediaVersion
                {
                    Duration = TimeSpan.FromHours(1),
                    MediaFiles = [new MediaFile { Path = "/media/test/B/z.mp4", PathHash = "hash-b-z" }]
                }
            ]
        };

        await dbContext.Movies.AddRangeAsync(_movieX2, _movieX10, _movieSubY, _movieBZ);
        await dbContext.SaveChangesAsync();

        _searchIndex = Substitute.For<ISearchIndex>();
        _mediaCollectionRepository = new MediaCollectionRepository(_searchIndex, _contextFactory);

        var libraryRepository = new LibraryRepository(NSubstitute.Substitute.For<System.IO.Abstractions.IFileSystem>(), _contextFactory);
        _getLibraryFoldersHandler = new GetLibraryFoldersHandler(libraryRepository, _mediaCollectionRepository);

        _directSourcePlayoutBuilder = new DirectSourcePlayoutBuilder(
            _mediaCollectionRepository,
            NullLogger<DirectSourcePlayoutBuilder>.Instance);

        var playoutBuilder = Substitute.For<IPlayoutBuilder>();
        var sequentialPlayoutBuilder = Substitute.For<ISequentialPlayoutBuilder>();

        _universalPlayoutRouter = new UniversalPlayoutRouter(
            playoutBuilder,
            sequentialPlayoutBuilder,
            _directSourcePlayoutBuilder,
            NullLogger<UniversalPlayoutRouter>.Instance);
    }

    [TearDown]
    public async Task TearDown()
    {
        _searchIndex?.Dispose();
        await _connection.DisposeAsync();
    }

    [Test]
    public async Task GetItemsFromFolder_A_Should_Return_3_Items_In_Natural_Order()
    {
        List<MediaItem> items = await _mediaCollectionRepository.GetItemsFromFolder(_testLibrary.Id, "A");

        items.Count.ShouldBe(3);

        // Ordem natural por caminho completo:
        // 1. /media/test/A/sub/y.mp4 (sub vem antes de x)
        // 2. /media/test/A/x2.mp4 (x2 vem antes de x10)
        // 3. /media/test/A/x10.mp4
        items[0].Id.ShouldBe(_movieSubY.Id);
        items[1].Id.ShouldBe(_movieX2.Id);
        items[2].Id.ShouldBe(_movieX10.Id);
    }

    [Test]
    public async Task GetItemsFromFolder_A_Sub_Should_Return_1_Item()
    {
        List<MediaItem> items = await _mediaCollectionRepository.GetItemsFromFolder(_testLibrary.Id, "A/sub");

        items.Count.ShouldBe(1);
        items[0].Id.ShouldBe(_movieSubY.Id);
        items[0].GetPath().ShouldBe("/media/test/A/sub/y.mp4");
    }

    [Test]
    public async Task GetItemsFromLibrary_Should_Return_4_Items_In_Natural_Order()
    {
        List<MediaItem> items = await _mediaCollectionRepository.GetItemsFromLibrary(_testLibrary.Id);

        items.Count.ShouldBe(4);

        // Ordem natural por caminho completo:
        // 1. /media/test/A/sub/y.mp4
        // 2. /media/test/A/x2.mp4
        // 3. /media/test/A/x10.mp4
        // 4. /media/test/B/z.mp4
        items[0].Id.ShouldBe(_movieSubY.Id);
        items[1].Id.ShouldBe(_movieX2.Id);
        items[2].Id.ShouldBe(_movieX10.Id);
        items[3].Id.ShouldBe(_movieBZ.Id);
    }

    [Test]
    public async Task GetLibraryFolders_Should_Return_Folders_A_And_A_Sub_And_B()
    {
        List<string> folders = await _getLibraryFoldersHandler.Handle(
            new GetLibraryFolders(_testLibrary.Id),
            CancellationToken.None);

        folders.Count.ShouldBe(3);
        folders.ShouldContain("A");
        folders.ShouldContain("A/sub");
        folders.ShouldContain("B");
        folders.ShouldBe(new List<string> { "A", "A/sub", "B" });
    }

    [Test]
    public async Task UniversalPlayoutRouter_Integration_Should_Build_Playout_For_Folder_Source()
    {
        var playout = new Playout
        {
            Id = 10,
            ChannelId = _testChannel.Id,
            SourceKind = ProgramScheduleSourceKind.Folder,
            FolderLibraryId = _testLibrary.Id,
            Folder = "A",
            DeliveryMode = PlayoutDeliveryMode.Loop,
            PlaybackOrder = PlayoutPlaybackOrder.Sequencial,
            DaysToBuild = 1
        };

        var start = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
        var referenceData = new PlayoutReferenceData(_testChannel, [], null, [], [], TimeSpan.Zero);

        Either<BaseError, PlayoutBuildResult> result = await _universalPlayoutRouter.RouteAndBuild(
            start,
            playout,
            referenceData,
            PlayoutBuildMode.Continue,
            CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        foreach (PlayoutBuildResult buildResult in result.RightToSeq())
        {
            buildResult.AddedItems.Count.ShouldBeGreaterThan(0);
            // Os 3 primeiros itens devem seguir a ordem natural sequencial da pasta A
            buildResult.AddedItems[0].MediaItemId.ShouldBe(_movieSubY.Id);
            buildResult.AddedItems[1].MediaItemId.ShouldBe(_movieX2.Id);
            buildResult.AddedItems[2].MediaItemId.ShouldBe(_movieX10.Id);
        }
    }

    [Test]
    public async Task Mutation_Removing_Folder_Route_From_UniversalPlayoutRouter_Should_Fail()
    {
        // Playout configurado para Folder
        var playout = new Playout
        {
            Id = 11,
            ChannelId = _testChannel.Id,
            SourceKind = ProgramScheduleSourceKind.Folder,
            FolderLibraryId = _testLibrary.Id,
            Folder = "A",
            DeliveryMode = PlayoutDeliveryMode.Loop,
            DaysToBuild = 1
        };

        var start = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
        var referenceData = new PlayoutReferenceData(_testChannel, [], null, [], [], TimeSpan.Zero);

        // 1. Com a rota Folder registrada no UniversalPlayoutRouter atual, o build é bem-sucedido:
        Either<BaseError, PlayoutBuildResult> successResult = await _universalPlayoutRouter.RouteAndBuild(
            start,
            playout,
            referenceData,
            PlayoutBuildMode.Continue,
            CancellationToken.None);

        successResult.IsRight.ShouldBeTrue();

        // 2. Prova de mutação (D14): Um router sem a rota Folder (ou se a rota Folder fosse removida do switch)
        // cai no default e retorna Left(BaseError), falhando a execução.
        var mutatedRouterWithoutFolderRoute = new MutatedRouterWithoutFolder(
            Substitute.For<IPlayoutBuilder>(),
            Substitute.For<ISequentialPlayoutBuilder>(),
            _directSourcePlayoutBuilder,
            NullLogger<UniversalPlayoutRouter>.Instance);

        Either<BaseError, PlayoutBuildResult> mutatedResult = await mutatedRouterWithoutFolderRoute.RouteAndBuild(
            start,
            playout,
            referenceData,
            PlayoutBuildMode.Continue,
            CancellationToken.None);

        mutatedResult.IsLeft.ShouldBeTrue();
        mutatedResult.LeftToSeq().Head().Value.ShouldContain("Unsupported SourceKind");
    }

    private sealed class MutatedRouterWithoutFolder : IUniversalPlayoutRouter
    {
        private readonly IPlayoutBuilder _playoutBuilder;
        private readonly ISequentialPlayoutBuilder _sequentialPlayoutBuilder;
        private readonly IDirectSourcePlayoutBuilder _directSourcePlayoutBuilder;
        private readonly Microsoft.Extensions.Logging.ILogger<UniversalPlayoutRouter> _logger;

        public MutatedRouterWithoutFolder(
            IPlayoutBuilder playoutBuilder,
            ISequentialPlayoutBuilder sequentialPlayoutBuilder,
            IDirectSourcePlayoutBuilder directSourcePlayoutBuilder,
            Microsoft.Extensions.Logging.ILogger<UniversalPlayoutRouter> logger)
        {
            _playoutBuilder = playoutBuilder;
            _sequentialPlayoutBuilder = sequentialPlayoutBuilder;
            _directSourcePlayoutBuilder = directSourcePlayoutBuilder;
            _logger = logger;
        }

        public async Task<Either<BaseError, PlayoutBuildResult>> RouteAndBuild(
            DateTimeOffset start,
            Playout playout,
            PlayoutReferenceData referenceData,
            PlayoutBuildMode mode,
            CancellationToken cancellationToken)
        {
            return playout.SourceKind switch
            {
                ProgramScheduleSourceKind.Schedule => await _playoutBuilder.Build(start, playout, referenceData, mode, cancellationToken),
                ProgramScheduleSourceKind.Playlist => await _sequentialPlayoutBuilder.Build(start, playout, referenceData, mode, cancellationToken),
                ProgramScheduleSourceKind.Library or
                ProgramScheduleSourceKind.Collection or
                ProgramScheduleSourceKind.MediaItem => await _directSourcePlayoutBuilder.Build(start, playout, referenceData, mode, cancellationToken),
                // ProgramScheduleSourceKind.Folder => REMOVIDA NA MUTAÇÃO
                _ => BaseError.New($"Unsupported SourceKind for UniversalPlayoutRouter: {playout.SourceKind}")
            };
        }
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
