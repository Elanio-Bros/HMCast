using System.Data.Common;
using System.Threading.Channels;
using ErsatzTV.Application;
using ErsatzTV.Application.Channels;
using ErsatzTV.Application.MediaItems;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Search;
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
using DomainChannel = ErsatzTV.Core.Domain.Channel;

namespace ErsatzTV.Tests.Channels;

[TestFixture]
public class ChannelFallbackSlateTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private ChannelWriter<IBackgroundServiceRequest> _channelWriter;
    private ISearchTargets _searchTargets;
    private int _ffmpegProfileId;
    private int _mediaItemId;
    private int _collectionId;
    private int _playlistId;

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
        var ffmpegProfile = new FFmpegProfile
        {
            Name = "Default Test Profile",
            ThreadCount = 0,
            Resolution = resolution
        };
        await dbContext.FFmpegProfiles.AddAsync(ffmpegProfile);

        var mediaSource = new LocalMediaSource();
        var library = new LocalLibrary
        {
            Name = "Test Fallback Library",
            MediaKind = LibraryMediaKind.OtherVideos,
            MediaSource = mediaSource
        };
        var libraryPath = new LibraryPath { Path = "/media/other", Library = library };
        await dbContext.LocalMediaSources.AddAsync(mediaSource);
        await dbContext.LocalLibraries.AddAsync(library);
        await dbContext.LibraryPaths.AddAsync(libraryPath);

        var otherVideo = new OtherVideo
        {
            LibraryPath = libraryPath,
            OtherVideoMetadata =
            [
                new OtherVideoMetadata { Title = "Fallback Slate Video" }
            ]
        };
        await dbContext.OtherVideos.AddAsync(otherVideo);

        var collection = new Collection { Name = "Fallback Slate Collection" };
        await dbContext.Collections.AddAsync(collection);

        var playlist = new Playlist { Name = "Fallback Slate Playlist" };
        await dbContext.Playlists.AddAsync(playlist);

        await dbContext.SaveChangesAsync();

        _ffmpegProfileId = ffmpegProfile.Id;
        _mediaItemId = otherVideo.Id;
        _collectionId = collection.Id;
        _playlistId = playlist.Id;

        _channelWriter = System.Threading.Channels.Channel.CreateUnbounded<IBackgroundServiceRequest>().Writer;
        _searchTargets = Substitute.For<ISearchTargets>();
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
    public async Task CreateChannelHandler_ShouldPersist_DisabledMode()
    {
        var handler = new CreateChannelHandler(_channelWriter, _contextFactory, _searchTargets);
        CreateChannel request = BuildCreateChannelRequest(
            "1.0",
            "Channel Disabled Fallback",
            FallbackSlateMode.Disabled);

        Either<BaseError, CreateChannelResult> result = await handler.Handle(request, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        int channelId = result.Match(s => s.ChannelId, _ => 0);
        channelId.ShouldBeGreaterThan(0);

        await using TvContext verifyContext = _contextFactory.CreateDbContext();
        DomainChannel? savedChannel = await verifyContext.Channels
            .Include(c => c.FallbackSlate)
            .SingleOrDefaultAsync(c => c.Id == channelId);

        savedChannel.ShouldNotBeNull();
        savedChannel.FallbackSlate.ShouldNotBeNull();
        savedChannel.FallbackSlate.Mode.ShouldBe(FallbackSlateMode.Disabled);
        savedChannel.FallbackSlate.MediaItemId.ShouldBeNull();
        savedChannel.FallbackSlate.CollectionId.ShouldBeNull();
        savedChannel.FallbackSlate.PlaylistId.ShouldBeNull();
    }

    [Test]
    public async Task CreateChannelHandler_ShouldPersist_SingleMediaMode()
    {
        var handler = new CreateChannelHandler(_channelWriter, _contextFactory, _searchTargets);
        CreateChannel request = BuildCreateChannelRequest(
            "2.0",
            "Channel SingleMedia Fallback",
            FallbackSlateMode.SingleMedia,
            fallbackMediaItemId: _mediaItemId);

        Either<BaseError, CreateChannelResult> result = await handler.Handle(request, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        int channelId = result.Match(s => s.ChannelId, _ => 0);
        channelId.ShouldBeGreaterThan(0);

        await using TvContext verifyContext = _contextFactory.CreateDbContext();
        DomainChannel? savedChannel = await verifyContext.Channels
            .Include(c => c.FallbackSlate)
            .SingleOrDefaultAsync(c => c.Id == channelId);

        savedChannel.ShouldNotBeNull();
        savedChannel.FallbackSlate.ShouldNotBeNull();
        savedChannel.FallbackSlate.Mode.ShouldBe(FallbackSlateMode.SingleMedia);
        savedChannel.FallbackSlate.MediaItemId.ShouldBe(_mediaItemId);
        savedChannel.FallbackSlate.CollectionId.ShouldBeNull();
        savedChannel.FallbackSlate.PlaylistId.ShouldBeNull();
    }

    [Test]
    public async Task CreateChannelHandler_ShouldPersist_CollectionMode()
    {
        var handler = new CreateChannelHandler(_channelWriter, _contextFactory, _searchTargets);
        CreateChannel request = BuildCreateChannelRequest(
            "3.0",
            "Channel Collection Fallback",
            FallbackSlateMode.Collection,
            fallbackCollectionId: _collectionId);

        Either<BaseError, CreateChannelResult> result = await handler.Handle(request, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        int channelId = result.Match(s => s.ChannelId, _ => 0);
        channelId.ShouldBeGreaterThan(0);

        await using TvContext verifyContext = _contextFactory.CreateDbContext();
        DomainChannel? savedChannel = await verifyContext.Channels
            .Include(c => c.FallbackSlate)
            .SingleOrDefaultAsync(c => c.Id == channelId);

        savedChannel.ShouldNotBeNull();
        savedChannel.FallbackSlate.ShouldNotBeNull();
        savedChannel.FallbackSlate.Mode.ShouldBe(FallbackSlateMode.Collection);
        savedChannel.FallbackSlate.CollectionId.ShouldBe(_collectionId);
        savedChannel.FallbackSlate.MediaItemId.ShouldBeNull();
        savedChannel.FallbackSlate.PlaylistId.ShouldBeNull();
    }

    [Test]
    public async Task CreateChannelHandler_ShouldPersist_PlaylistMode()
    {
        var handler = new CreateChannelHandler(_channelWriter, _contextFactory, _searchTargets);
        CreateChannel request = BuildCreateChannelRequest(
            "4.0",
            "Channel Playlist Fallback",
            FallbackSlateMode.Playlist,
            fallbackPlaylistId: _playlistId);

        Either<BaseError, CreateChannelResult> result = await handler.Handle(request, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        int channelId = result.Match(s => s.ChannelId, _ => 0);
        channelId.ShouldBeGreaterThan(0);

        await using TvContext verifyContext = _contextFactory.CreateDbContext();
        DomainChannel? savedChannel = await verifyContext.Channels
            .Include(c => c.FallbackSlate)
            .SingleOrDefaultAsync(c => c.Id == channelId);

        savedChannel.ShouldNotBeNull();
        savedChannel.FallbackSlate.ShouldNotBeNull();
        savedChannel.FallbackSlate.Mode.ShouldBe(FallbackSlateMode.Playlist);
        savedChannel.FallbackSlate.PlaylistId.ShouldBe(_playlistId);
        savedChannel.FallbackSlate.MediaItemId.ShouldBeNull();
        savedChannel.FallbackSlate.CollectionId.ShouldBeNull();
    }

    [Test]
    public async Task UpdateChannelHandler_ShouldPersist_ModeTransitions()
    {
        var createHandler = new CreateChannelHandler(_channelWriter, _contextFactory, _searchTargets);
        // Iniciar com Collection
        CreateChannel createRequest = BuildCreateChannelRequest(
            "5.0",
            "Transition Channel",
            FallbackSlateMode.Collection,
            fallbackCollectionId: _collectionId);

        Either<BaseError, CreateChannelResult> createResult = await createHandler.Handle(createRequest, CancellationToken.None);
        createResult.IsRight.ShouldBeTrue();
        int channelId = createResult.Match(s => s.ChannelId, _ => 0);

        var updateHandler = new UpdateChannelHandler(_channelWriter, _contextFactory, _searchTargets);

        // 1. Transição: Collection -> SingleMedia
        UpdateChannel updateRequest1 = BuildUpdateChannelRequest(
            channelId,
            "5.0",
            "Transition Channel Updated 1",
            FallbackSlateMode.SingleMedia,
            fallbackMediaItemId: _mediaItemId);

        Either<BaseError, ChannelViewModel> updateResult1 = await updateHandler.Handle(updateRequest1, CancellationToken.None);
        updateResult1.IsRight.ShouldBeTrue();
        updateResult1.Match(
            vm =>
            {
                vm.FallbackSlateMode.ShouldBe(FallbackSlateMode.SingleMedia);
                vm.FallbackMediaItemId.ShouldBe(_mediaItemId);
                vm.FallbackCollectionId.ShouldBeNull();
                vm.FallbackPlaylistId.ShouldBeNull();
            },
            error => Assert.Fail(error.Value));

        await using (TvContext verifyContext1 = _contextFactory.CreateDbContext())
        {
            DomainChannel? reloaded = await verifyContext1.Channels
                .Include(c => c.FallbackSlate)
                .SingleOrDefaultAsync(c => c.Id == channelId);

            reloaded.ShouldNotBeNull();
            reloaded.FallbackSlate.ShouldNotBeNull();
            reloaded.FallbackSlate.Mode.ShouldBe(FallbackSlateMode.SingleMedia);
            reloaded.FallbackSlate.MediaItemId.ShouldBe(_mediaItemId);
            reloaded.FallbackSlate.CollectionId.ShouldBeNull();
            reloaded.FallbackSlate.PlaylistId.ShouldBeNull();
        }

        // 2. Transição: SingleMedia -> Playlist
        UpdateChannel updateRequest2 = BuildUpdateChannelRequest(
            channelId,
            "5.0",
            "Transition Channel Updated 2",
            FallbackSlateMode.Playlist,
            fallbackPlaylistId: _playlistId);

        Either<BaseError, ChannelViewModel> updateResult2 = await updateHandler.Handle(updateRequest2, CancellationToken.None);
        updateResult2.IsRight.ShouldBeTrue();
        updateResult2.Match(
            vm =>
            {
                vm.FallbackSlateMode.ShouldBe(FallbackSlateMode.Playlist);
                vm.FallbackPlaylistId.ShouldBe(_playlistId);
                vm.FallbackMediaItemId.ShouldBeNull();
                vm.FallbackCollectionId.ShouldBeNull();
            },
            error => Assert.Fail(error.Value));

        await using (TvContext verifyContext2 = _contextFactory.CreateDbContext())
        {
            DomainChannel? reloaded = await verifyContext2.Channels
                .Include(c => c.FallbackSlate)
                .SingleOrDefaultAsync(c => c.Id == channelId);

            reloaded.ShouldNotBeNull();
            reloaded.FallbackSlate.ShouldNotBeNull();
            reloaded.FallbackSlate.Mode.ShouldBe(FallbackSlateMode.Playlist);
            reloaded.FallbackSlate.PlaylistId.ShouldBe(_playlistId);
            reloaded.FallbackSlate.MediaItemId.ShouldBeNull();
            reloaded.FallbackSlate.CollectionId.ShouldBeNull();
        }

        // 3. Transição: Playlist -> Disabled
        UpdateChannel updateRequest3 = BuildUpdateChannelRequest(
            channelId,
            "5.0",
            "Transition Channel Updated 3",
            FallbackSlateMode.Disabled);

        Either<BaseError, ChannelViewModel> updateResult3 = await updateHandler.Handle(updateRequest3, CancellationToken.None);
        updateResult3.IsRight.ShouldBeTrue();
        updateResult3.Match(
            vm =>
            {
                vm.FallbackSlateMode.ShouldBe(FallbackSlateMode.Disabled);
                vm.FallbackMediaItemId.ShouldBeNull();
                vm.FallbackCollectionId.ShouldBeNull();
                vm.FallbackPlaylistId.ShouldBeNull();
            },
            error => Assert.Fail(error.Value));

        await using (TvContext verifyContext3 = _contextFactory.CreateDbContext())
        {
            DomainChannel? reloaded = await verifyContext3.Channels
                .Include(c => c.FallbackSlate)
                .SingleOrDefaultAsync(c => c.Id == channelId);

            reloaded.ShouldNotBeNull();
            reloaded.FallbackSlate.ShouldNotBeNull();
            reloaded.FallbackSlate.Mode.ShouldBe(FallbackSlateMode.Disabled);
            reloaded.FallbackSlate.MediaItemId.ShouldBeNull();
            reloaded.FallbackSlate.CollectionId.ShouldBeNull();
            reloaded.FallbackSlate.PlaylistId.ShouldBeNull();
        }
    }

    [Test]
    public async Task ChannelRepository_GetAll_And_GetChannel_ShouldInclude_FallbackSlate()
    {
        var handler = new CreateChannelHandler(_channelWriter, _contextFactory, _searchTargets);
        CreateChannel request = BuildCreateChannelRequest(
            "6.0",
            "Repository Fallback Test Channel",
            FallbackSlateMode.SingleMedia,
            fallbackMediaItemId: _mediaItemId);

        Either<BaseError, CreateChannelResult> result = await handler.Handle(request, CancellationToken.None);
        result.IsRight.ShouldBeTrue();
        int channelId = result.Match(s => s.ChannelId, _ => 0);

        var repository = new ChannelRepository(_contextFactory);

        // Testar GetChannel
        Option<DomainChannel> maybeChannel = await repository.GetChannel(channelId);
        maybeChannel.IsSome.ShouldBeTrue();
        foreach (DomainChannel channel in maybeChannel)
        {
            channel.FallbackSlate.ShouldNotBeNull();
            channel.FallbackSlate.Mode.ShouldBe(FallbackSlateMode.SingleMedia);
            channel.FallbackSlate.MediaItemId.ShouldBe(_mediaItemId);
        }

        // Testar GetAll
        List<DomainChannel> allChannels = await repository.GetAll(CancellationToken.None);
        DomainChannel? foundChannel = allChannels.FirstOrDefault(c => c.Id == channelId);
        foundChannel.ShouldNotBeNull();
        foundChannel.FallbackSlate.ShouldNotBeNull();
        foundChannel.FallbackSlate.Mode.ShouldBe(FallbackSlateMode.SingleMedia);
        foundChannel.FallbackSlate.MediaItemId.ShouldBe(_mediaItemId);
    }

    [Test]
    public async Task GetFallbackMediaItems_ShouldReturn_AllMediaItems()
    {
        var handler = new GetFallbackMediaItemsHandler(_contextFactory);
        List<NamedMediaItemViewModel> items = await handler.Handle(new GetFallbackMediaItems(), CancellationToken.None);

        items.ShouldNotBeEmpty();
        items.Any(i => i.MediaItemId == _mediaItemId && i.Name.Contains("Fallback Slate Video")).ShouldBeTrue();
    }

    private CreateChannel BuildCreateChannelRequest(
        string number,
        string name,
        FallbackSlateMode fallbackMode,
        int? fallbackMediaItemId = null,
        int? fallbackCollectionId = null,
        int? fallbackPlaylistId = null,
        bool fallbackIsLoop = true) =>
        new(
            Name: name,
            Number: number,
            Group: "TestGroup",
            Categories: "Test",
            FFmpegProfileId: _ffmpegProfileId,
            SlugSeconds: null,
            Logo: null,
            StreamSelectorMode: ChannelStreamSelectorMode.Default,
            StreamSelector: null,
            PreferredAudioLanguageCode: null,
            PreferredAudioTitle: null,
            PlayoutSource: ChannelPlayoutSource.Generated,
            PlayoutMode: ChannelPlayoutMode.Continuous,
            MirrorSourceChannelId: null,
            PlayoutOffset: null,
            StreamingEngine: StreamingEngine.Next,
            NextEngineTextSubtitleMode: NextEngineTextSubtitleMode.Burn,
            StreamingMode: StreamingMode.HttpLiveStreamingSegmenter,
            PreferredSubtitleLanguageCode: null,
            SubtitleMode: ChannelSubtitleMode.None,
            MusicVideoCreditsMode: ChannelMusicVideoCreditsMode.None,
            MusicVideoCreditsTemplate: null,
            SongVideoMode: ChannelSongVideoMode.Default,
            TranscodeMode: ChannelTranscodeMode.OnDemand,
            IdleBehavior: ChannelIdleBehavior.StopOnDisconnect,
            IsEnabled: true,
            ShowInEpg: true,
            Mode: ChannelMode.Television,
            PreCache: 2,
            FallbackSlateMode: fallbackMode,
            FallbackMediaItemId: fallbackMediaItemId,
            FallbackCollectionId: fallbackCollectionId,
            FallbackPlaylistId: fallbackPlaylistId,
            FallbackIsLoop: fallbackIsLoop);

    private UpdateChannel BuildUpdateChannelRequest(
        int channelId,
        string number,
        string name,
        FallbackSlateMode fallbackMode,
        int? fallbackMediaItemId = null,
        int? fallbackCollectionId = null,
        int? fallbackPlaylistId = null,
        bool fallbackIsLoop = true) =>
        new(
            ChannelId: channelId,
            Name: name,
            Number: number,
            Group: "TestGroup",
            Categories: "Test",
            FFmpegProfileId: _ffmpegProfileId,
            SlugSeconds: null,
            Logo: null,
            StreamSelectorMode: ChannelStreamSelectorMode.Default,
            StreamSelector: null,
            PreferredAudioLanguageCode: null,
            PreferredAudioTitle: null,
            PlayoutSource: ChannelPlayoutSource.Generated,
            PlayoutMode: ChannelPlayoutMode.Continuous,
            MirrorSourceChannelId: null,
            PlayoutOffset: null,
            StreamingEngine: StreamingEngine.Next,
            NextEngineTextSubtitleMode: NextEngineTextSubtitleMode.Burn,
            StreamingMode: StreamingMode.HttpLiveStreamingSegmenter,
            PreferredSubtitleLanguageCode: null,
            SubtitleMode: ChannelSubtitleMode.None,
            MusicVideoCreditsMode: ChannelMusicVideoCreditsMode.None,
            MusicVideoCreditsTemplate: null,
            SongVideoMode: ChannelSongVideoMode.Default,
            TranscodeMode: ChannelTranscodeMode.OnDemand,
            IdleBehavior: ChannelIdleBehavior.StopOnDisconnect,
            IsEnabled: true,
            ShowInEpg: true,
            Mode: ChannelMode.Television,
            PreCache: 2,
            FallbackSlateMode: fallbackMode,
            FallbackMediaItemId: fallbackMediaItemId,
            FallbackCollectionId: fallbackCollectionId,
            FallbackPlaylistId: fallbackPlaylistId,
            FallbackIsLoop: fallbackIsLoop);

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
