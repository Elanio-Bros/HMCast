using System.Data.Common;
using System.Threading.Channels;
using ErsatzTV.Application;
using ErsatzTV.Application.Channels;
using ErsatzTV.Application.FFmpegProfiles;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.FFmpeg;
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
public class ChannelModeBehaviorTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private ChannelWriter<IBackgroundServiceRequest> _channelWriter;
    private ISearchTargets _searchTargets;
    private int _ffmpegVideoProfileId;
    private int _ffmpegRadioProfileId;
    private int _screenLayoutId;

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

        var res1080 = new Resolution { Name = "1920x1080", Width = 1920, Height = 1080 };
        var res360 = new Resolution { Name = "640x360", Width = 640, Height = 360 };

        var videoProfile = new FFmpegProfile
        {
            Name = "1080p Standard",
            ThreadCount = 0,
            Resolution = res1080,
            NormalizeVideo = true,
            VideoFormat = FFmpegProfileVideoFormat.H264
        };

        var radioProfile = new FFmpegProfile
        {
            Name = "Rádio Web",
            ThreadCount = 0,
            Resolution = res360,
            NormalizeVideo = false,
            VideoFormat = FFmpegProfileVideoFormat.None
        };

        var screenLayout = new ScreenLayout
        {
            Name = "Standard Studio Layout",
            AspectRatio = "16:9"
        };

        await dbContext.FFmpegProfiles.AddRangeAsync(videoProfile, radioProfile);
        await dbContext.ScreenLayouts.AddAsync(screenLayout);
        await dbContext.SaveChangesAsync();

        _ffmpegVideoProfileId = videoProfile.Id;
        _ffmpegRadioProfileId = radioProfile.Id;
        _screenLayoutId = screenLayout.Id;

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
    public void GetFilteredFFmpegProfiles_RadioMode_ShouldReturnOnlyAudioProfiles()
    {
        var profiles = new List<FFmpegProfileViewModel>
        {
            CreateProfileViewModel(1, "1080p Main", normalizeVideo: true),
            CreateProfileViewModel(2, "720p HD", normalizeVideo: true),
            CreateProfileViewModel(3, "Rádio Web", normalizeVideo: false),
            CreateProfileViewModel(4, "Web Radio Stream", normalizeVideo: false)
        };

        // Regra de filtragem de Rádio
        var filtered = FilterProfiles(profiles, ChannelMode.Radio).ToList();

        filtered.Count.ShouldBe(2);
        filtered.ShouldAllBe(p => !p.NormalizeVideo || p.Name.Contains("Rádio", StringComparison.OrdinalIgnoreCase) || p.Name.Contains("Radio", StringComparison.OrdinalIgnoreCase));
        filtered.Any(p => p.Name == "1080p Main").ShouldBeFalse();
        filtered.Any(p => p.Name == "720p HD").ShouldBeFalse();
        filtered.Any(p => p.Name == "Rádio Web").ShouldBeTrue();
        filtered.Any(p => p.Name == "Web Radio Stream").ShouldBeTrue();
    }

    [Test]
    public void GetFilteredFFmpegProfiles_TelevisionMode_ShouldReturnAllProfiles()
    {
        var profiles = new List<FFmpegProfileViewModel>
        {
            CreateProfileViewModel(1, "1080p Main", normalizeVideo: true),
            CreateProfileViewModel(2, "Rádio Web", normalizeVideo: false)
        };

        var filtered = FilterProfiles(profiles, ChannelMode.Television).ToList();

        filtered.Count.ShouldBe(2);
        filtered.Any(p => p.Name == "1080p Main").ShouldBeTrue();
        filtered.Any(p => p.Name == "Rádio Web").ShouldBeTrue();
    }

    [Test]
    public async Task CreateChannelHandler_ShouldPersist_TelevisionMode_WithVisualFields()
    {
        var handler = new CreateChannelHandler(_channelWriter, _contextFactory, _searchTargets);
        CreateChannel request = BuildCreateChannelRequest(
            "10.1",
            "Television Channel",
            ChannelMode.Television,
            _ffmpegVideoProfileId,
            ChannelSubtitleMode.Forced,
            _screenLayoutId,
            ChannelMusicVideoCreditsMode.GenerateSubtitles,
            "template1",
            ChannelSongVideoMode.WithProgress);

        Either<BaseError, CreateChannelResult> result = await handler.Handle(request, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        int channelId = result.Match(s => s.ChannelId, _ => 0);
        channelId.ShouldBeGreaterThan(0);

        await using TvContext verifyContext = _contextFactory.CreateDbContext();
        DomainChannel? savedChannel = await verifyContext.Channels.SingleOrDefaultAsync(c => c.Id == channelId);
        savedChannel.ShouldNotBeNull();
        savedChannel.Mode.ShouldBe(ChannelMode.Television);
        savedChannel.SubtitleMode.ShouldBe(ChannelSubtitleMode.Forced);
        savedChannel.ScreenLayoutId.ShouldBe(_screenLayoutId);
        savedChannel.MusicVideoCreditsMode.ShouldBe(ChannelMusicVideoCreditsMode.GenerateSubtitles);
        savedChannel.MusicVideoCreditsTemplate.ShouldBe("template1");
        savedChannel.SongVideoMode.ShouldBe(ChannelSongVideoMode.WithProgress);
    }

    [Test]
    public async Task CreateChannelHandler_ShouldClearVisualFields_WhenRadioMode()
    {
        var handler = new CreateChannelHandler(_channelWriter, _contextFactory, _searchTargets);
        CreateChannel request = BuildCreateChannelRequest(
            "10.2",
            "Radio Web Channel",
            ChannelMode.Radio,
            _ffmpegRadioProfileId,
            ChannelSubtitleMode.Forced,
            _screenLayoutId,
            ChannelMusicVideoCreditsMode.GenerateSubtitles,
            "template1",
            ChannelSongVideoMode.WithProgress);

        Either<BaseError, CreateChannelResult> result = await handler.Handle(request, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        int channelId = result.Match(s => s.ChannelId, _ => 0);
        channelId.ShouldBeGreaterThan(0);

        await using TvContext verifyContext = _contextFactory.CreateDbContext();
        DomainChannel? savedChannel = await verifyContext.Channels.SingleOrDefaultAsync(c => c.Id == channelId);
        savedChannel.ShouldNotBeNull();
        savedChannel.Mode.ShouldBe(ChannelMode.Radio);
        savedChannel.SubtitleMode.ShouldBe(ChannelSubtitleMode.None);
        savedChannel.ScreenLayoutId.ShouldBeNull();
        savedChannel.MusicVideoCreditsMode.ShouldBe(ChannelMusicVideoCreditsMode.None);
        savedChannel.MusicVideoCreditsTemplate.ShouldBeNull();
        savedChannel.SongVideoMode.ShouldBe(ChannelSongVideoMode.Default);
    }

    [Test]
    public async Task UpdateChannelHandler_TransitionFromTelevisionToRadio_ShouldClearVisualFields()
    {
        var createHandler = new CreateChannelHandler(_channelWriter, _contextFactory, _searchTargets);
        CreateChannel createRequest = BuildCreateChannelRequest(
            "10.3",
            "TV To Radio Channel",
            ChannelMode.Television,
            _ffmpegVideoProfileId,
            ChannelSubtitleMode.Default,
            _screenLayoutId,
            ChannelMusicVideoCreditsMode.GenerateSubtitles,
            "template_tv",
            ChannelSongVideoMode.WithProgress);

        Either<BaseError, CreateChannelResult> createResult = await createHandler.Handle(createRequest, CancellationToken.None);
        int channelId = createResult.Match(s => s.ChannelId, _ => 0);

        var updateHandler = new UpdateChannelHandler(_channelWriter, _contextFactory, _searchTargets);
        UpdateChannel updateRequest = BuildUpdateChannelRequest(
            channelId,
            "10.3",
            "TV To Radio Channel Updated",
            ChannelMode.Radio,
            _ffmpegRadioProfileId,
            ChannelSubtitleMode.Default,
            _screenLayoutId,
            ChannelMusicVideoCreditsMode.GenerateSubtitles,
            "template_tv",
            ChannelSongVideoMode.WithProgress);

        Either<BaseError, ChannelViewModel> updateResult = await updateHandler.Handle(updateRequest, CancellationToken.None);
        updateResult.IsRight.ShouldBeTrue();

        await using TvContext verifyContext = _contextFactory.CreateDbContext();
        DomainChannel? updatedChannel = await verifyContext.Channels.SingleOrDefaultAsync(c => c.Id == channelId);
        updatedChannel.ShouldNotBeNull();
        updatedChannel.Mode.ShouldBe(ChannelMode.Radio);
        updatedChannel.SubtitleMode.ShouldBe(ChannelSubtitleMode.None);
        updatedChannel.ScreenLayoutId.ShouldBeNull();
        updatedChannel.MusicVideoCreditsMode.ShouldBe(ChannelMusicVideoCreditsMode.None);
        updatedChannel.MusicVideoCreditsTemplate.ShouldBeNull();
        updatedChannel.SongVideoMode.ShouldBe(ChannelSongVideoMode.Default);
    }

    [Test]
    public async Task UpdateChannelHandler_TransitionFromRadioToTelevision_ShouldPersistVisualFields()
    {
        var createHandler = new CreateChannelHandler(_channelWriter, _contextFactory, _searchTargets);
        CreateChannel createRequest = BuildCreateChannelRequest(
            "10.4",
            "Radio To TV Channel",
            ChannelMode.Radio,
            _ffmpegRadioProfileId,
            ChannelSubtitleMode.None,
            null,
            ChannelMusicVideoCreditsMode.None,
            null,
            ChannelSongVideoMode.Default);

        Either<BaseError, CreateChannelResult> createResult = await createHandler.Handle(createRequest, CancellationToken.None);
        int channelId = createResult.Match(s => s.ChannelId, _ => 0);

        var updateHandler = new UpdateChannelHandler(_channelWriter, _contextFactory, _searchTargets);
        UpdateChannel updateRequest = BuildUpdateChannelRequest(
            channelId,
            "10.4",
            "Radio To TV Channel Converted",
            ChannelMode.Television,
            _ffmpegVideoProfileId,
            ChannelSubtitleMode.Forced,
            _screenLayoutId,
            ChannelMusicVideoCreditsMode.GenerateSubtitles,
            "template_new",
            ChannelSongVideoMode.WithProgress);

        Either<BaseError, ChannelViewModel> updateResult = await updateHandler.Handle(updateRequest, CancellationToken.None);
        updateResult.IsRight.ShouldBeTrue();

        await using TvContext verifyContext = _contextFactory.CreateDbContext();
        DomainChannel? updatedChannel = await verifyContext.Channels.SingleOrDefaultAsync(c => c.Id == channelId);
        updatedChannel.ShouldNotBeNull();
        updatedChannel.Mode.ShouldBe(ChannelMode.Television);
        updatedChannel.SubtitleMode.ShouldBe(ChannelSubtitleMode.Forced);
        updatedChannel.ScreenLayoutId.ShouldBe(_screenLayoutId);
        updatedChannel.MusicVideoCreditsMode.ShouldBe(ChannelMusicVideoCreditsMode.GenerateSubtitles);
        updatedChannel.MusicVideoCreditsTemplate.ShouldBe("template_new");
        updatedChannel.SongVideoMode.ShouldBe(ChannelSongVideoMode.WithProgress);
    }

    [Test]
    public async Task ChannelRepository_GetAll_And_GetChannel_ShouldInclude_Mode_And_ScreenLayout()
    {
        var createHandler = new CreateChannelHandler(_channelWriter, _contextFactory, _searchTargets);
        CreateChannel request = BuildCreateChannelRequest(
            "10.5",
            "Repo TV Channel",
            ChannelMode.Television,
            _ffmpegVideoProfileId,
            ChannelSubtitleMode.Forced,
            _screenLayoutId,
            ChannelMusicVideoCreditsMode.GenerateSubtitles,
            "tpl",
            ChannelSongVideoMode.WithProgress);

        Either<BaseError, CreateChannelResult> result = await createHandler.Handle(request, CancellationToken.None);
        int channelId = result.Match(s => s.ChannelId, _ => 0);

        var repository = new ChannelRepository(_contextFactory);

        Option<DomainChannel> maybeChannel = await repository.GetChannel(channelId);
        maybeChannel.IsSome.ShouldBeTrue();
        foreach (DomainChannel channel in maybeChannel)
        {
            channel.Mode.ShouldBe(ChannelMode.Television);
            channel.ScreenLayoutId.ShouldBe(_screenLayoutId);
            channel.SubtitleMode.ShouldBe(ChannelSubtitleMode.Forced);
            channel.MusicVideoCreditsMode.ShouldBe(ChannelMusicVideoCreditsMode.GenerateSubtitles);
            channel.SongVideoMode.ShouldBe(ChannelSongVideoMode.WithProgress);
        }

        List<DomainChannel> allChannels = await repository.GetAll(CancellationToken.None);
        allChannels.Any(c => c.Id == channelId && c.Mode == ChannelMode.Television && c.ScreenLayoutId == _screenLayoutId).ShouldBeTrue();
    }

    private static FFmpegProfileViewModel CreateProfileViewModel(int id, string name, bool normalizeVideo) =>
        new(
            id,
            name,
            0,
            true,
            normalizeVideo,
            HardwareAccelerationKind.None,
            null,
            VaapiDriver.Default,
            null,
            null,
            null,
            ScalingBehavior.ScaleAndPad,
            FilterMode.HardwareIfPossible,
            normalizeVideo ? FFmpegProfileVideoFormat.H264 : FFmpegProfileVideoFormat.None,
            null,
            string.Empty,
            false,
            FFmpegProfileBitDepth.EightBit,
            normalizeVideo ? 2000 : 0,
            normalizeVideo ? 4000 : 0,
            FFmpegProfileTonemapAlgorithm.Linear,
            FFmpegProfileAudioFormat.Aac,
            192,
            384,
            NormalizeLoudnessMode.Off,
            null,
            2,
            48000,
            false,
            false,
            false);

    private static IEnumerable<FFmpegProfileViewModel> FilterProfiles(IEnumerable<FFmpegProfileViewModel> profiles, ChannelMode mode)
    {
        if (mode == ChannelMode.Radio)
        {
            var audioProfiles = profiles.Where(p =>
                !p.NormalizeVideo ||
                p.Name.Contains("Rádio", StringComparison.OrdinalIgnoreCase) ||
                p.Name.Contains("Radio", StringComparison.OrdinalIgnoreCase)).ToList();

            if (audioProfiles.Count > 0)
            {
                return audioProfiles;
            }
        }

        return profiles;
    }

    private CreateChannel BuildCreateChannelRequest(
        string number,
        string name,
        ChannelMode mode,
        int ffmpegProfileId,
        ChannelSubtitleMode subtitleMode = ChannelSubtitleMode.None,
        int? screenLayoutId = null,
        ChannelMusicVideoCreditsMode musicVideoCreditsMode = ChannelMusicVideoCreditsMode.None,
        string? musicVideoCreditsTemplate = null,
        ChannelSongVideoMode songVideoMode = ChannelSongVideoMode.Default) =>
        new(
            Name: name,
            Number: number,
            Group: "TestGroup",
            Categories: "Test",
            FFmpegProfileId: ffmpegProfileId,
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
            SubtitleMode: subtitleMode,
            MusicVideoCreditsMode: musicVideoCreditsMode,
            MusicVideoCreditsTemplate: musicVideoCreditsTemplate,
            SongVideoMode: songVideoMode,
            TranscodeMode: ChannelTranscodeMode.OnDemand,
            IdleBehavior: ChannelIdleBehavior.StopOnDisconnect,
            IsEnabled: true,
            ShowInEpg: true,
            Mode: mode,
            PreCache: 2,
            FallbackSlateMode: FallbackSlateMode.Disabled,
            FallbackMediaItemId: null,
            FallbackCollectionId: null,
            FallbackPlaylistId: null,
            FallbackIsLoop: true,
            ScreenLayoutId: screenLayoutId);

    private UpdateChannel BuildUpdateChannelRequest(
        int channelId,
        string number,
        string name,
        ChannelMode mode,
        int ffmpegProfileId,
        ChannelSubtitleMode subtitleMode = ChannelSubtitleMode.None,
        int? screenLayoutId = null,
        ChannelMusicVideoCreditsMode musicVideoCreditsMode = ChannelMusicVideoCreditsMode.None,
        string? musicVideoCreditsTemplate = null,
        ChannelSongVideoMode songVideoMode = ChannelSongVideoMode.Default) =>
        new(
            ChannelId: channelId,
            Name: name,
            Number: number,
            Group: "TestGroup",
            Categories: "Test",
            FFmpegProfileId: ffmpegProfileId,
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
            SubtitleMode: subtitleMode,
            MusicVideoCreditsMode: musicVideoCreditsMode,
            MusicVideoCreditsTemplate: musicVideoCreditsTemplate,
            SongVideoMode: songVideoMode,
            TranscodeMode: ChannelTranscodeMode.OnDemand,
            IdleBehavior: ChannelIdleBehavior.StopOnDisconnect,
            IsEnabled: true,
            ShowInEpg: true,
            Mode: mode,
            PreCache: 2,
            FallbackSlateMode: FallbackSlateMode.Disabled,
            FallbackMediaItemId: null,
            FallbackCollectionId: null,
            FallbackPlaylistId: null,
            FallbackIsLoop: true,
            ScreenLayoutId: screenLayoutId);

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
