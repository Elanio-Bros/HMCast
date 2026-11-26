using System;
using System.Collections.Generic;
using System.Data.Common;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using System.Xml.Linq;
using ErsatzTV.Application;
using ErsatzTV.Application.MediaItems;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Scheduling;
using ErsatzTV.Core.Interfaces.Repositories;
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

namespace ErsatzTV.Tests.Playouts;

[TestFixture]
public class UniversalPlayoutSourceKindsTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private Channel<IBackgroundServiceRequest> _workerChannel;

    private Channel _testChannel;
    private ProgramSchedule _testSchedule;
    private Playlist _testPlaylist;
    private LocalLibrary _testLibrary;
    private Collection _testCollection;
    private Movie _testMovie;

    private static T Unwrap<T>(Option<T> opt) =>
        opt.Match(v => v, () => throw new InvalidOperationException("Option was None"));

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
        _workerChannel = System.Threading.Channels.Channel.CreateUnbounded<IBackgroundServiceRequest>();

        await using TvContext dbContext = _contextFactory.CreateDbContext();
        await dbContext.Database.EnsureCreatedAsync();

        var resolution = new Resolution { Id = 1, Name = "1920x1080", Width = 1920, Height = 1080 };
        await dbContext.Resolutions.AddAsync(resolution);

        var ffmpegProfile = new FFmpegProfile
        {
            Id = 1,
            Name = "Test Profile",
            ResolutionId = 1,
            ThreadCount = 0
        };
        await dbContext.FFmpegProfiles.AddAsync(ffmpegProfile);

        _testChannel = new Channel(Guid.NewGuid())
        {
            Id = 1,
            Number = "1.1",
            Name = "Canal de Teste 6 Origens",
            FFmpegProfileId = 1,
            PlayoutMode = ChannelPlayoutMode.Continuous,
            Mode = ChannelMode.Television
        };
        await dbContext.Channels.AddAsync(_testChannel);

        _testSchedule = new ProgramSchedule { Id = 10, Name = "Grade 24h" };
        await dbContext.ProgramSchedules.AddAsync(_testSchedule);

        _testPlaylist = new Playlist { Id = 20, Name = "Playlist Geral" };
        await dbContext.Playlists.AddAsync(_testPlaylist);

        var mediaSource = new LocalMediaSource { Id = 1 };
        await dbContext.LocalMediaSources.AddAsync(mediaSource);

        var libPath = new LibraryPath { Id = 100, LibraryId = 30, Path = "/media/filmes" };
        _testLibrary = new LocalLibrary
        {
            Id = 30,
            Name = "Biblioteca Filmes",
            MediaKind = LibraryMediaKind.Movies,
            MediaSourceId = 1,
            Paths = new List<LibraryPath> { libPath }
        };
        await dbContext.LocalLibraries.AddAsync(_testLibrary);

        _testCollection = new Collection { Id = 50, Name = "Coleção Favoritos" };
        await dbContext.Collections.AddAsync(_testCollection);

        _testMovie = new Movie
        {
            Id = 500,
            LibraryPathId = libPath.Id,
            MovieMetadata = new List<MovieMetadata>
            {
                new() { Title = "Filme de Teste", Year = 2024 }
            },
            MediaVersions = new List<MediaVersion>
            {
                new()
                {
                    Duration = TimeSpan.FromMinutes(90),
                    MediaFiles = new List<MediaFile> { new() { Path = "/media/filmes/Desenhos/teste.mp4", PathHash = "hash-teste" } }
                }
            },
            Collections = new List<Collection> { _testCollection }
        };
        await dbContext.Movies.AddAsync(_testMovie);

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
    public async Task Create_And_GetById_Should_Persist_And_Restore_Each_Of_The_6_Sources()
    {
        var createHandler = new CreateUniversalPlayoutHandler(
            _workerChannel.Writer,
            new ErsatzTV.Infrastructure.Data.Repositories.PlayoutRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ChannelRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ProgramScheduleRepository(_contextFactory));
        var getHandler = new GetUniversalPlayoutByIdHandler(
            new ErsatzTV.Infrastructure.Data.Repositories.PlayoutRepository(_contextFactory));

        // 1. Origem Schedule
        var cmdSchedule = new CreateUniversalPlayout(
            _testChannel.Id,
            ProgramScheduleSourceKind.Schedule,
            _testSchedule.Id,
            ScheduleFile: null,
            DeliveryMode: PlayoutDeliveryMode.Loop,
            DaysToBuild: 2,
            ScreenLayoutId: null,
            CalendarMode: PlayoutCalendarMode.SempreAtivo,
            CalendarRules: new List<PlayoutCalendarRuleDto>(),
            IsEnabled: false);

        var resSchedule = await createHandler.Handle(cmdSchedule, CancellationToken.None);
        resSchedule.IsRight.ShouldBeTrue();
        int playoutScheduleId = resSchedule.RightToSeq().Head().PlayoutId;

        Option<UniversalPlayoutViewModel> vmSchedule = await getHandler.Handle(new GetUniversalPlayoutById(playoutScheduleId), CancellationToken.None);
        vmSchedule.IsSome.ShouldBeTrue();
        Unwrap(vmSchedule).SourceKind.ShouldBe(ProgramScheduleSourceKind.Schedule);
        Unwrap(vmSchedule).SourceId.ShouldBe(_testSchedule.Id);

        // 2. Origem Playlist
        var cmdPlaylist = new CreateUniversalPlayout(
            _testChannel.Id,
            ProgramScheduleSourceKind.Playlist,
            _testPlaylist.Id,
            ScheduleFile: null,
            DeliveryMode: PlayoutDeliveryMode.Loop,
            DaysToBuild: 2,
            ScreenLayoutId: null,
            CalendarMode: PlayoutCalendarMode.SempreAtivo,
            CalendarRules: new List<PlayoutCalendarRuleDto>(),
            IsEnabled: false);

        var resPlaylist = await createHandler.Handle(cmdPlaylist, CancellationToken.None);
        resPlaylist.IsRight.ShouldBeTrue();
        int playoutPlaylistId = resPlaylist.RightToSeq().Head().PlayoutId;

        Option<UniversalPlayoutViewModel> vmPlaylist = await getHandler.Handle(new GetUniversalPlayoutById(playoutPlaylistId), CancellationToken.None);
        vmPlaylist.IsSome.ShouldBeTrue();
        Unwrap(vmPlaylist).SourceKind.ShouldBe(ProgramScheduleSourceKind.Playlist);
        Unwrap(vmPlaylist).SourceId.ShouldBe(_testPlaylist.Id);

        // 3. Origem Library
        var cmdLibrary = new CreateUniversalPlayout(
            _testChannel.Id,
            ProgramScheduleSourceKind.Library,
            _testLibrary.Id,
            ScheduleFile: null,
            DeliveryMode: PlayoutDeliveryMode.Loop,
            DaysToBuild: 2,
            ScreenLayoutId: null,
            CalendarMode: PlayoutCalendarMode.SempreAtivo,
            CalendarRules: new List<PlayoutCalendarRuleDto>(),
            IsEnabled: false);

        var resLibrary = await createHandler.Handle(cmdLibrary, CancellationToken.None);
        resLibrary.IsRight.ShouldBeTrue();
        int playoutLibraryId = resLibrary.RightToSeq().Head().PlayoutId;

        Option<UniversalPlayoutViewModel> vmLibrary = await getHandler.Handle(new GetUniversalPlayoutById(playoutLibraryId), CancellationToken.None);
        vmLibrary.IsSome.ShouldBeTrue();
        Unwrap(vmLibrary).SourceKind.ShouldBe(ProgramScheduleSourceKind.Library);
        Unwrap(vmLibrary).SourceId.ShouldBe(_testLibrary.Id);

        // 4. Origem Folder
        var cmdFolder = new CreateUniversalPlayout(
            _testChannel.Id,
            ProgramScheduleSourceKind.Folder,
            _testLibrary.Id,
            ScheduleFile: null,
            DeliveryMode: PlayoutDeliveryMode.Loop,
            DaysToBuild: 2,
            ScreenLayoutId: null,
            CalendarMode: PlayoutCalendarMode.SempreAtivo,
            CalendarRules: new List<PlayoutCalendarRuleDto>(),
            IsEnabled: false,
            FolderLibraryId: _testLibrary.Id,
            Folder: "Desenhos/Classicos");

        var resFolder = await createHandler.Handle(cmdFolder, CancellationToken.None);
        resFolder.IsRight.ShouldBeTrue();
        int playoutFolderId = resFolder.RightToSeq().Head().PlayoutId;

        Option<UniversalPlayoutViewModel> vmFolder = await getHandler.Handle(new GetUniversalPlayoutById(playoutFolderId), CancellationToken.None);
        vmFolder.IsSome.ShouldBeTrue();
        Unwrap(vmFolder).SourceKind.ShouldBe(ProgramScheduleSourceKind.Folder);
        Unwrap(vmFolder).SourceId.ShouldBe(_testLibrary.Id);
        Unwrap(vmFolder).FolderLibraryId.ShouldBe(_testLibrary.Id);
        Unwrap(vmFolder).Folder.ShouldBe("Desenhos/Classicos");

        // 5. Origem Collection
        var cmdCollection = new CreateUniversalPlayout(
            _testChannel.Id,
            ProgramScheduleSourceKind.Collection,
            _testCollection.Id,
            ScheduleFile: null,
            DeliveryMode: PlayoutDeliveryMode.Loop,
            DaysToBuild: 2,
            ScreenLayoutId: null,
            CalendarMode: PlayoutCalendarMode.SempreAtivo,
            CalendarRules: new List<PlayoutCalendarRuleDto>(),
            IsEnabled: false);

        var resCollection = await createHandler.Handle(cmdCollection, CancellationToken.None);
        resCollection.IsRight.ShouldBeTrue();
        int playoutCollectionId = resCollection.RightToSeq().Head().PlayoutId;

        Option<UniversalPlayoutViewModel> vmCollection = await getHandler.Handle(new GetUniversalPlayoutById(playoutCollectionId), CancellationToken.None);
        vmCollection.IsSome.ShouldBeTrue();
        Unwrap(vmCollection).SourceKind.ShouldBe(ProgramScheduleSourceKind.Collection);
        Unwrap(vmCollection).SourceId.ShouldBe(_testCollection.Id);

        // 6. Origem MediaItem (com filtro por pasta)
        var cmdMediaItemFolder = new CreateUniversalPlayout(
            _testChannel.Id,
            ProgramScheduleSourceKind.MediaItem,
            _testMovie.Id,
            ScheduleFile: null,
            DeliveryMode: PlayoutDeliveryMode.PlayOnce,
            DaysToBuild: 2,
            ScreenLayoutId: null,
            CalendarMode: PlayoutCalendarMode.SempreAtivo,
            CalendarRules: new List<PlayoutCalendarRuleDto>(),
            IsEnabled: false,
            FolderLibraryId: _testLibrary.Id,
            Folder: "Desenhos");

        var resMediaItemFolder = await createHandler.Handle(cmdMediaItemFolder, CancellationToken.None);
        resMediaItemFolder.IsRight.ShouldBeTrue();
        int playoutMediaItemFolderId = resMediaItemFolder.RightToSeq().Head().PlayoutId;

        Option<UniversalPlayoutViewModel> vmMediaItemFolder = await getHandler.Handle(new GetUniversalPlayoutById(playoutMediaItemFolderId), CancellationToken.None);
        vmMediaItemFolder.IsSome.ShouldBeTrue();
        Unwrap(vmMediaItemFolder).SourceKind.ShouldBe(ProgramScheduleSourceKind.MediaItem);
        Unwrap(vmMediaItemFolder).SourceId.ShouldBe(_testMovie.Id);
        Unwrap(vmMediaItemFolder).FolderLibraryId.ShouldBe(_testLibrary.Id);
        Unwrap(vmMediaItemFolder).Folder.ShouldBe("Desenhos");

        // 6b. Origem MediaItem (com filtro por coleção)
        var cmdMediaItemCol = new CreateUniversalPlayout(
            _testChannel.Id,
            ProgramScheduleSourceKind.MediaItem,
            _testMovie.Id,
            ScheduleFile: null,
            DeliveryMode: PlayoutDeliveryMode.Loop,
            DaysToBuild: 2,
            ScreenLayoutId: null,
            CalendarMode: PlayoutCalendarMode.SempreAtivo,
            CalendarRules: new List<PlayoutCalendarRuleDto>(),
            IsEnabled: false,
            FolderLibraryId: null,
            Folder: $"collection:{_testCollection.Id}");

        var resMediaItemCol = await createHandler.Handle(cmdMediaItemCol, CancellationToken.None);
        resMediaItemCol.IsRight.ShouldBeTrue();
        int playoutMediaItemColId = resMediaItemCol.RightToSeq().Head().PlayoutId;

        Option<UniversalPlayoutViewModel> vmMediaItemCol = await getHandler.Handle(new GetUniversalPlayoutById(playoutMediaItemColId), CancellationToken.None);
        vmMediaItemCol.IsSome.ShouldBeTrue();
        Unwrap(vmMediaItemCol).SourceKind.ShouldBe(ProgramScheduleSourceKind.MediaItem);
        Unwrap(vmMediaItemCol).SourceId.ShouldBe(_testMovie.Id);
        Unwrap(vmMediaItemCol).Folder.ShouldBe($"collection:{_testCollection.Id}");
    }

    [Test]
    public async Task UpdateUniversalPlayout_Should_Switch_Between_Different_Sources_And_Maintain_Values()
    {
        var createHandler = new CreateUniversalPlayoutHandler(
            _workerChannel.Writer,
            new ErsatzTV.Infrastructure.Data.Repositories.PlayoutRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ChannelRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ProgramScheduleRepository(_contextFactory));
        var updateHandler = new UpdateUniversalPlayoutHandler(
            _workerChannel.Writer,
            new ErsatzTV.Infrastructure.Data.Repositories.PlayoutRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ChannelRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ProgramScheduleRepository(_contextFactory));
        var getHandler = new GetUniversalPlayoutByIdHandler(
            new ErsatzTV.Infrastructure.Data.Repositories.PlayoutRepository(_contextFactory));

        // Cria inicialmente com Schedule
        var createCmd = new CreateUniversalPlayout(
            _testChannel.Id,
            ProgramScheduleSourceKind.Schedule,
            _testSchedule.Id,
            ScheduleFile: null,
            DeliveryMode: PlayoutDeliveryMode.Loop,
            DaysToBuild: 2,
            ScreenLayoutId: null,
            CalendarMode: PlayoutCalendarMode.SempreAtivo,
            CalendarRules: new List<PlayoutCalendarRuleDto>(),
            IsEnabled: false);

        var createRes = await createHandler.Handle(createCmd, CancellationToken.None);
        createRes.IsRight.ShouldBeTrue();
        int playoutId = createRes.RightToSeq().Head().PlayoutId;

        // Atualiza para Folder
        var updateToFolder = new UpdateUniversalPlayout(
            playoutId,
            ProgramScheduleSourceKind.Folder,
            _testLibrary.Id,
            ScheduleFile: null,
            DeliveryMode: PlayoutDeliveryMode.Loop,
            DaysToBuild: 2,
            ScreenLayoutId: null,
            CalendarMode: PlayoutCalendarMode.SempreAtivo,
            CalendarRules: new List<PlayoutCalendarRuleDto>(),
            IsEnabled: false,
            FolderLibraryId: _testLibrary.Id,
            Folder: "Filmes/Acao");

        var updateRes1 = await updateHandler.Handle(updateToFolder, CancellationToken.None);
        updateRes1.IsRight.ShouldBeTrue();

        Option<UniversalPlayoutViewModel> vmFolder = await getHandler.Handle(new GetUniversalPlayoutById(playoutId), CancellationToken.None);
        vmFolder.IsSome.ShouldBeTrue();
        Unwrap(vmFolder).SourceKind.ShouldBe(ProgramScheduleSourceKind.Folder);
        Unwrap(vmFolder).SourceId.ShouldBe(_testLibrary.Id);
        Unwrap(vmFolder).FolderLibraryId.ShouldBe(_testLibrary.Id);
        Unwrap(vmFolder).Folder.ShouldBe("Filmes/Acao");

        // Atualiza para MediaItem
        var updateToMediaItem = new UpdateUniversalPlayout(
            playoutId,
            ProgramScheduleSourceKind.MediaItem,
            _testMovie.Id,
            ScheduleFile: null,
            DeliveryMode: PlayoutDeliveryMode.PlayOnce,
            DaysToBuild: 2,
            ScreenLayoutId: null,
            CalendarMode: PlayoutCalendarMode.SempreAtivo,
            CalendarRules: new List<PlayoutCalendarRuleDto>(),
            IsEnabled: false,
            FolderLibraryId: _testLibrary.Id,
            Folder: "Desenhos");

        var updateRes2 = await updateHandler.Handle(updateToMediaItem, CancellationToken.None);
        updateRes2.IsRight.ShouldBeTrue();

        Option<UniversalPlayoutViewModel> vmMediaItem = await getHandler.Handle(new GetUniversalPlayoutById(playoutId), CancellationToken.None);
        vmMediaItem.IsSome.ShouldBeTrue();
        Unwrap(vmMediaItem).SourceKind.ShouldBe(ProgramScheduleSourceKind.MediaItem);
        Unwrap(vmMediaItem).SourceId.ShouldBe(_testMovie.Id);
        Unwrap(vmMediaItem).FolderLibraryId.ShouldBe(_testLibrary.Id);
        Unwrap(vmMediaItem).Folder.ShouldBe("Desenhos");
    }

    [Test]
    public async Task GetMediaItemsByFilter_Should_Query_Repository_And_Map_ViewModels()
    {
        var mockRepo = Substitute.For<IMediaCollectionRepository>();

        var movie1 = new Movie
        {
            Id = 101,
            MovieMetadata = new List<MovieMetadata> { new() { Title = "Batman Begins", Year = 2005 } },
            MediaVersions = new List<MediaVersion> { new() { Duration = TimeSpan.FromHours(2), MediaFiles = new List<MediaFile> { new() { Path = "/movies/batman.mp4" } } } }
        };
        var movie2 = new Movie
        {
            Id = 102,
            MovieMetadata = new List<MovieMetadata> { new() { Title = "Avengers", Year = 2012 } },
            MediaVersions = new List<MediaVersion> { new() { Duration = TimeSpan.FromHours(2), MediaFiles = new List<MediaFile> { new() { Path = "/movies/avengers.mp4" } } } }
        };

        mockRepo.GetItemsFromLibrary(30).Returns(new List<MediaItem> { movie1, movie2 });
        mockRepo.GetItemsFromFolder(30, "Acao").Returns(new List<MediaItem> { movie2 });
        mockRepo.GetItems(50).Returns(new List<MediaItem> { movie1 });

        var handler = new GetMediaItemsByFilterHandler(mockRepo);

        // Filtro Library
        var libResult = await handler.Handle(new GetMediaItemsByFilter(MediaItemFilterKind.Library, LibraryId: 30), CancellationToken.None);
        libResult.Count.ShouldBe(2);
        libResult[0].Name.ShouldBe("Avengers (2012)");
        libResult[1].Name.ShouldBe("Batman Begins (2005)");

        // Filtro Folder
        var folderResult = await handler.Handle(new GetMediaItemsByFilter(MediaItemFilterKind.Folder, LibraryId: 30, Folder: "Acao"), CancellationToken.None);
        folderResult.Count.ShouldBe(1);
        folderResult[0].MediaItemId.ShouldBe(102);

        // Filtro Collection
        var colResult = await handler.Handle(new GetMediaItemsByFilter(MediaItemFilterKind.Collection, CollectionId: 50), CancellationToken.None);
        colResult.Count.ShouldBe(1);
        colResult[0].MediaItemId.ShouldBe(101);
    }

    [Test]
    public async Task GetMediaItemFilterDetails_Should_Return_Item_Metadata_Library_Folder_And_Collections()
    {
        var mockRepo = Substitute.For<IMediaCollectionRepository>();
        mockRepo.GetMovie(_testMovie.Id).Returns(new List<Movie> { _testMovie });

        var mediaItemRepository = new MediaItemRepository(_contextFactory, Substitute.For<ErsatzTV.Core.Interfaces.Metadata.ILanguageCodeService>());
        var handler = new GetMediaItemFilterDetailsHandler(mediaItemRepository, mockRepo);

        Option<MediaItemFilterDetailsViewModel> maybe = await handler.Handle(new GetMediaItemFilterDetails(_testMovie.Id), CancellationToken.None);

        maybe.IsSome.ShouldBeTrue();
        MediaItemFilterDetailsViewModel details = Unwrap(maybe);
        details.MediaItemId.ShouldBe(_testMovie.Id);
        details.Name.ShouldBe("Filme de Teste (2024)");
        details.LibraryId.ShouldBe(30);
        details.Folder.ShouldBe("Desenhos");
        details.CollectionIds.ShouldContain(50);
    }

    [Test]
    public void UniversalPlayoutDialog_Resx_Should_Have_Full_Key_Parity_Including_Source_And_Filter_Keys()
    {
        string currentDir = TestContext.CurrentContext.TestDirectory;
        string ersatzTvDir = null;
        for (var i = 0; i < 6; i++)
        {
            string candidate = Path.Combine(currentDir, "ErsatzTV");
            if (Directory.Exists(candidate) && File.Exists(Path.Combine(candidate, "ErsatzTV.csproj")))
            {
                ersatzTvDir = candidate;
                break;
            }

            DirectoryInfo parent = Directory.GetParent(currentDir);
            if (parent == null) break;
            currentDir = parent.FullName;
        }

        ersatzTvDir.ShouldNotBeNull();

        string neutralPath = Path.Combine(ersatzTvDir, "Locals", "Shared", "UniversalPlayoutDialog.resx");
        string ptBrPath = Path.Combine(ersatzTvDir, "Locals", "Shared", "UniversalPlayoutDialog.pt-br.resx");

        File.Exists(neutralPath).ShouldBeTrue();
        File.Exists(ptBrPath).ShouldBeTrue();

        XDocument neutralDoc = XDocument.Load(neutralPath);
        XDocument ptBrDoc = XDocument.Load(ptBrPath);

        var neutralKeys = neutralDoc.Root.Elements("data")
            .Select(e => e.Attribute("name").Value)
            .ToHashSet();

        var ptBrKeys = ptBrDoc.Root.Elements("data")
            .Select(e => e.Attribute("name").Value)
            .ToHashSet();

        // Paridade 100%
        neutralKeys.ShouldBe(ptBrKeys);

        // Chaves específicas das 6 origens
        neutralKeys.ShouldContain("Source_Schedule");
        neutralKeys.ShouldContain("Source_Playlist");
        neutralKeys.ShouldContain("Source_Library");
        neutralKeys.ShouldContain("Source_Folder");
        neutralKeys.ShouldContain("Source_Collection");
        neutralKeys.ShouldContain("Source_MediaItem");

        neutralKeys.ShouldContain("Label_FolderLibrary");
        neutralKeys.ShouldContain("Required_FolderLibrary");
        neutralKeys.ShouldContain("Label_Folder");
        neutralKeys.ShouldContain("Required_Folder");

        neutralKeys.ShouldContain("Label_MediaItemFilter");
        neutralKeys.ShouldContain("Filter_Library");
        neutralKeys.ShouldContain("Filter_Folder");
        neutralKeys.ShouldContain("Filter_Collection");
        neutralKeys.ShouldContain("Label_MediaItem");
        neutralKeys.ShouldContain("Required_MediaItem");
        neutralKeys.ShouldContain("Loading_Folders");
        neutralKeys.ShouldContain("Empty_NoFoldersFound");
        neutralKeys.ShouldContain("Loading_MediaItems");
        neutralKeys.ShouldContain("Empty_NoMediaItemsFound");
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
