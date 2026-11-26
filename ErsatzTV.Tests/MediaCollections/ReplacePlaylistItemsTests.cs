using System.Data.Common;
using ErsatzTV.Application.MediaCollections;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Infrastructure;
using ErsatzTV.Infrastructure.Data;
using LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Tests.MediaCollections;

[TestFixture]
public class ReplacePlaylistItemsTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private int _playlistId;
    private int _movieAId;
    private int _movieBId;
    private int _movieCId;
    private int _collectionId;
    private int _smartCollectionId;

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

        var mediaSource = new LocalMediaSource();
        var library = new LocalLibrary
        {
            Name = "Test Movies",
            MediaKind = LibraryMediaKind.Movies,
            MediaSource = mediaSource
        };
        var libraryPath = new LibraryPath { Path = "/media/movies", Library = library };
        await dbContext.LocalMediaSources.AddAsync(mediaSource);
        await dbContext.LocalLibraries.AddAsync(library);
        await dbContext.LibraryPaths.AddAsync(libraryPath);
        await dbContext.SaveChangesAsync();

        var movieA = new Movie
        {
            LibraryPathId = libraryPath.Id,
            MovieMetadata = [new MovieMetadata { Title = "Movie A", ReleaseDate = new DateTime(2010, 1, 1) }],
            MediaVersions = [new MediaVersion { Duration = TimeSpan.FromHours(1), MediaFiles = [new MediaFile { Path = "/movies/a.mkv", PathHash = "hash-a" }] }]
        };
        var movieB = new Movie
        {
            LibraryPathId = libraryPath.Id,
            MovieMetadata = [new MovieMetadata { Title = "Movie B", ReleaseDate = new DateTime(2015, 1, 1) }],
            MediaVersions = [new MediaVersion { Duration = TimeSpan.FromHours(1), MediaFiles = [new MediaFile { Path = "/movies/b.mkv", PathHash = "hash-b" }] }]
        };
        var movieC = new Movie
        {
            LibraryPathId = libraryPath.Id,
            MovieMetadata = [new MovieMetadata { Title = "Movie C", ReleaseDate = new DateTime(2020, 1, 1) }],
            MediaVersions = [new MediaVersion { Duration = TimeSpan.FromHours(1), MediaFiles = [new MediaFile { Path = "/movies/c.mkv", PathHash = "hash-c" }] }]
        };

        await dbContext.Movies.AddRangeAsync(movieA, movieB, movieC);

        var collection = new Collection
        {
            Name = "Test Collection",
            UseCustomPlaybackOrder = false
        };
        await dbContext.Collections.AddAsync(collection);

        var smartCollection = new SmartCollection
        {
            Name = "Test Smart Collection",
            Query = "type:movie"
        };
        await dbContext.SmartCollections.AddAsync(smartCollection);

        var playlist = new Playlist
        {
            Name = "Test Playlist"
        };
        await dbContext.Playlists.AddAsync(playlist);
        await dbContext.SaveChangesAsync();

        _playlistId = playlist.Id;
        _movieAId = movieA.Id;
        _movieBId = movieB.Id;
        _movieCId = movieC.Id;
        _collectionId = collection.Id;
        _smartCollectionId = smartCollection.Id;
    }

    [TearDown]
    public async Task TearDown()
    {
        await _connection.DisposeAsync();
    }

    [Test]
    public async Task ReplacePlaylistItems_Should_Persist_And_Reload_Items_In_New_Order()
    {
        var handler = new ReplacePlaylistItemsHandler(new ErsatzTV.Infrastructure.Data.Repositories.MediaCollectionRepository(Substitute.For<ErsatzTV.Core.Interfaces.Search.ISearchIndex>(), _contextFactory));

        // 1. Initial items: Movie A (0), Movie B (1), Movie C (2) with IsRerun
        var initialItems = new List<ReplacePlaylistItem>
        {
            new(0, CollectionType.Movie, null, null, _movieAId, PlaybackOrder.Shuffle, 1, true, true, false, null),
            new(1, CollectionType.Movie, null, null, _movieBId, PlaybackOrder.ShuffleInOrder, 2, true, true, true, 7),
            new(2, CollectionType.Movie, null, null, _movieCId, PlaybackOrder.Chronological, 1, true, true, false, null)
        };

        Either<BaseError, List<PlaylistItemViewModel>> initialResult = await handler.Handle(
            new ReplacePlaylistItems(_playlistId, "Test Playlist", initialItems),
            CancellationToken.None);

        initialResult.IsRight.ShouldBeTrue();
        List<PlaylistItemViewModel> initialList = initialResult.RightToSeq().Head();
        initialList.Count.ShouldBe(3);
        initialList[0].MediaItem.MediaItemId.ShouldBe(_movieAId);
        initialList[0].Index.ShouldBe(0);
        initialList[1].MediaItem.MediaItemId.ShouldBe(_movieBId);
        initialList[1].Index.ShouldBe(1);
        initialList[1].IsRerun.ShouldBeTrue();
        initialList[1].RerunWindowDays.ShouldBe(7);
        initialList[2].MediaItem.MediaItemId.ShouldBe(_movieCId);
        initialList[2].Index.ShouldBe(2);

        // 2. Reorder items: Movie C (index 0), Movie A (index 1), Movie B (index 2)
        var reorderedItems = new List<ReplacePlaylistItem>
        {
            new(0, CollectionType.Movie, null, null, _movieCId, PlaybackOrder.Chronological, 1, true, true, false, null),
            new(1, CollectionType.Movie, null, null, _movieAId, PlaybackOrder.Shuffle, 1, true, true, false, null),
            new(2, CollectionType.Movie, null, null, _movieBId, PlaybackOrder.ShuffleInOrder, 2, true, true, true, 14)
        };

        Either<BaseError, List<PlaylistItemViewModel>> reorderResult = await handler.Handle(
            new ReplacePlaylistItems(_playlistId, "Renamed Playlist", reorderedItems),
            CancellationToken.None);

        reorderResult.IsRight.ShouldBeTrue();
        List<PlaylistItemViewModel> reorderedList = reorderResult.RightToSeq().Head();
        reorderedList.Count.ShouldBe(3);

        reorderedList[0].MediaItem.MediaItemId.ShouldBe(_movieCId);
        reorderedList[0].Index.ShouldBe(0);

        reorderedList[1].MediaItem.MediaItemId.ShouldBe(_movieAId);
        reorderedList[1].Index.ShouldBe(1);

        reorderedList[2].MediaItem.MediaItemId.ShouldBe(_movieBId);
        reorderedList[2].Index.ShouldBe(2);
        reorderedList[2].IsRerun.ShouldBeTrue();
        reorderedList[2].RerunWindowDays.ShouldBe(14);

        // 3. Verify directly in the database
        await using TvContext dbContext = _contextFactory.CreateDbContext();
        Playlist playlist = await dbContext.Playlists
            .Include(p => p.Items)
            .SingleAsync(p => p.Id == _playlistId);

        playlist.Name.ShouldBe("Renamed Playlist");
        playlist.Items.Count.ShouldBe(3);

        PlaylistItem item0 = playlist.Items.Single(i => i.Index == 0);
        item0.MediaItemId.ShouldBe(_movieCId);

        PlaylistItem item1 = playlist.Items.Single(i => i.Index == 1);
        item1.MediaItemId.ShouldBe(_movieAId);

        PlaylistItem item2 = playlist.Items.Single(i => i.Index == 2);
        item2.MediaItemId.ShouldBe(_movieBId);
        item2.IsRerun.ShouldBeTrue();
        item2.RerunWindowDays.ShouldBe(14);
    }

    [Test]
    public async Task ReplacePlaylistItems_Should_Support_Collections_And_SmartCollections()
    {
        var handler = new ReplacePlaylistItemsHandler(new ErsatzTV.Infrastructure.Data.Repositories.MediaCollectionRepository(Substitute.For<ErsatzTV.Core.Interfaces.Search.ISearchIndex>(), _contextFactory));

        var items = new List<ReplacePlaylistItem>
        {
            new(0, CollectionType.Collection, _collectionId, null, null, PlaybackOrder.Shuffle, 5, true, true, false, null),
            new(1, CollectionType.SmartCollection, null, _smartCollectionId, null, PlaybackOrder.Chronological, 3, true, true, true, 30)
        };

        Either<BaseError, List<PlaylistItemViewModel>> result = await handler.Handle(
            new ReplacePlaylistItems(_playlistId, "Mixed Playlist", items),
            CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        List<PlaylistItemViewModel> list = result.RightToSeq().Head();
        list.Count.ShouldBe(2);

        list[0].CollectionType.ShouldBe(CollectionType.Collection);
        list[0].Collection.Id.ShouldBe(_collectionId);
        list[0].Count.ShouldBe(5);

        list[1].CollectionType.ShouldBe(CollectionType.SmartCollection);
        list[1].SmartCollection.Id.ShouldBe(_smartCollectionId);
        list[1].Count.ShouldBe(3);
        list[1].IsRerun.ShouldBeTrue();
        list[1].RerunWindowDays.ShouldBe(30);

        // Verify database
        await using TvContext dbContext = _contextFactory.CreateDbContext();
        Playlist playlist = await dbContext.Playlists
            .Include(p => p.Items)
            .SingleAsync(p => p.Id == _playlistId);

        playlist.Items.Count.ShouldBe(2);
        playlist.Items.Single(i => i.Index == 0).CollectionId.ShouldBe(_collectionId);
        playlist.Items.Single(i => i.Index == 1).SmartCollectionId.ShouldBe(_smartCollectionId);
    }

    [Test]
    public async Task ReplacePlaylistItems_Should_Fail_When_Playlist_Does_Not_Exist()
    {
        var handler = new ReplacePlaylistItemsHandler(new ErsatzTV.Infrastructure.Data.Repositories.MediaCollectionRepository(Substitute.For<ErsatzTV.Core.Interfaces.Search.ISearchIndex>(), _contextFactory));

        var items = new List<ReplacePlaylistItem>
        {
            new(0, CollectionType.Movie, null, null, _movieAId, PlaybackOrder.Shuffle, 1, true, true, false, null)
        };

        Either<BaseError, List<PlaylistItemViewModel>> result = await handler.Handle(
            new ReplacePlaylistItems(99999, "Nonexistent", items),
            CancellationToken.None);

        result.IsLeft.ShouldBeTrue();
        result.LeftToSeq().Head().Value.ShouldContain("does not exist");
    }

    [Test]
    public async Task ReplacePlaylistItems_Should_Fail_When_Required_Id_Is_Missing()
    {
        var handler = new ReplacePlaylistItemsHandler(new ErsatzTV.Infrastructure.Data.Repositories.MediaCollectionRepository(Substitute.For<ErsatzTV.Core.Interfaces.Search.ISearchIndex>(), _contextFactory));

        var invalidMovieItem = new List<ReplacePlaylistItem>
        {
            new(0, CollectionType.Movie, null, null, null, PlaybackOrder.Shuffle, 1, true, true, false, null)
        };

        Either<BaseError, List<PlaylistItemViewModel>> result = await handler.Handle(
            new ReplacePlaylistItems(_playlistId, "Invalid Movie", invalidMovieItem),
            CancellationToken.None);

        result.IsLeft.ShouldBeTrue();
        result.LeftToSeq().Head().Value.ShouldContain("[MediaItem] is required");
    }

    [Test]
    public async Task ReplacePlaylistItems_Should_Persist_Commercials_And_Reload_Intact()
    {
        int preset1Id;
        int preset2Id;

        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var preset1 = new CommercialPreset { Name = "Vinheta Inicial", Kind = CommercialKind.Preroll };
            var preset2 = new CommercialPreset { Name = "Filler de Fim", Kind = CommercialKind.Filler };
            await dbContext.CommercialPresets.AddRangeAsync(preset1, preset2);
            await dbContext.SaveChangesAsync();

            preset1Id = preset1.Id;
            preset2Id = preset2.Id;
        }

        var handler = new ReplacePlaylistItemsHandler(new ErsatzTV.Infrastructure.Data.Repositories.MediaCollectionRepository(Substitute.For<ErsatzTV.Core.Interfaces.Search.ISearchIndex>(), _contextFactory));

        var commercials = new List<ReplacePlaylistItemCommercial>
        {
            new(preset1Id, CommercialBreakPlacement.BeforeItem),
            new(preset2Id, CommercialBreakPlacement.AfterItem)
        };

        var items = new List<ReplacePlaylistItem>
        {
            new(0, CollectionType.Movie, null, null, _movieAId, PlaybackOrder.Shuffle, 1, true, true, false, null, commercials)
        };

        Either<BaseError, List<PlaylistItemViewModel>> result = await handler.Handle(
            new ReplacePlaylistItems(_playlistId, "Playlist com Comerciais", items),
            CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        List<PlaylistItemViewModel> list = result.RightToSeq().Head();
        list.Count.ShouldBe(1);
        list[0].Commercials.Count.ShouldBe(2);
        list[0].Commercials[0].CommercialPresetId.ShouldBe(preset1Id);
        list[0].Commercials[0].CommercialPresetName.ShouldBe("Vinheta Inicial");
        list[0].Commercials[0].Placement.ShouldBe(CommercialBreakPlacement.BeforeItem);
        list[0].Commercials[1].CommercialPresetId.ShouldBe(preset2Id);
        list[0].Commercials[1].CommercialPresetName.ShouldBe("Filler de Fim");
        list[0].Commercials[1].Placement.ShouldBe(CommercialBreakPlacement.AfterItem);

        var getHandler = new GetPlaylistItemsHandler(new ErsatzTV.Infrastructure.Data.Repositories.MediaCollectionRepository(Substitute.For<ErsatzTV.Core.Interfaces.Search.ISearchIndex>(), _contextFactory));
        List<PlaylistItemViewModel> reloaded = await getHandler.Handle(
            new GetPlaylistItems(_playlistId),
            CancellationToken.None);

        reloaded.Count.ShouldBe(1);
        reloaded[0].Commercials.Count.ShouldBe(2);
        reloaded[0].Commercials[0].CommercialPresetId.ShouldBe(preset1Id);
        reloaded[0].Commercials[0].CommercialPresetName.ShouldBe("Vinheta Inicial");
        reloaded[0].Commercials[0].Placement.ShouldBe(CommercialBreakPlacement.BeforeItem);
        reloaded[0].Commercials[1].CommercialPresetId.ShouldBe(preset2Id);
        reloaded[0].Commercials[1].CommercialPresetName.ShouldBe("Filler de Fim");
        reloaded[0].Commercials[1].Placement.ShouldBe(CommercialBreakPlacement.AfterItem);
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
