using System.Data.Common;
using System.Threading.Channels;
using ErsatzTV.Application;
using ErsatzTV.Application.Channels;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Search;
using ErsatzTV.Infrastructure;
using ErsatzTV.Infrastructure.Data;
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
public class ChannelIdleBehaviorTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private ChannelWriter<IBackgroundServiceRequest> _channelWriter;
    private ISearchTargets _searchTargets;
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
        await dbContext.SaveChangesAsync();
        _ffmpegProfileId = ffmpegProfile.Id;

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
    [TestCase(ChannelIdleBehavior.StopOnDisconnect)]
    [TestCase(ChannelIdleBehavior.KeepRunning)]
    [TestCase(ChannelIdleBehavior.PreCache)]
    public async Task CreateChannelHandler_ShouldPersist_IdleBehavior(ChannelIdleBehavior idleBehavior)
    {
        var handler = new CreateChannelHandler(_channelWriter, _contextFactory, _searchTargets);
        string channelNumber = $"10.{(int)idleBehavior}";
        CreateChannel request = BuildCreateChannelRequest(channelNumber, $"Test Channel {idleBehavior}", idleBehavior);

        Either<BaseError, CreateChannelResult> result = await handler.Handle(request, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        int channelId = 0;
        result.Match(
            success => channelId = success.ChannelId,
            error => Assert.Fail(error.Value));

        channelId.ShouldBeGreaterThan(0);

        await using TvContext verifyContext = _contextFactory.CreateDbContext();
        DomainChannel? savedChannel = await verifyContext.Channels.FindAsync(channelId);
        savedChannel.ShouldNotBeNull();
        savedChannel.IdleBehavior.ShouldBe(idleBehavior);
    }

    [Test]
    public async Task UpdateChannelHandler_ShouldPersist_IdleBehavior_Transitions()
    {
        var createHandler = new CreateChannelHandler(_channelWriter, _contextFactory, _searchTargets);
        CreateChannel createRequest = BuildCreateChannelRequest("100", "Initial Channel", ChannelIdleBehavior.StopOnDisconnect);

        Either<BaseError, CreateChannelResult> createResult = await createHandler.Handle(createRequest, CancellationToken.None);
        createResult.IsRight.ShouldBeTrue();
        int channelId = 0;
        createResult.Match(
            success => channelId = success.ChannelId,
            error => Assert.Fail(error.Value));

        var updateHandler = new UpdateChannelHandler(_channelWriter, _contextFactory, _searchTargets);

        // 1. Transition: StopOnDisconnect -> KeepRunning
        UpdateChannel updateRequest1 = BuildUpdateChannelRequest(channelId, "100", "Updated Channel", ChannelIdleBehavior.KeepRunning);
        Either<BaseError, ChannelViewModel> updateResult1 = await updateHandler.Handle(updateRequest1, CancellationToken.None);

        updateResult1.IsRight.ShouldBeTrue();
        updateResult1.Match(
            vm => vm.IdleBehavior.ShouldBe(ChannelIdleBehavior.KeepRunning),
            error => Assert.Fail(error.Value));

        await using (TvContext verifyContext1 = _contextFactory.CreateDbContext())
        {
            DomainChannel? reloaded = await verifyContext1.Channels.FindAsync(channelId);
            reloaded.ShouldNotBeNull();
            reloaded.IdleBehavior.ShouldBe(ChannelIdleBehavior.KeepRunning);
        }

        // 2. Transition: KeepRunning -> PreCache
        UpdateChannel updateRequest2 = BuildUpdateChannelRequest(channelId, "100", "Updated Channel", ChannelIdleBehavior.PreCache);
        Either<BaseError, ChannelViewModel> updateResult2 = await updateHandler.Handle(updateRequest2, CancellationToken.None);

        updateResult2.IsRight.ShouldBeTrue();
        updateResult2.Match(
            vm => vm.IdleBehavior.ShouldBe(ChannelIdleBehavior.PreCache),
            error => Assert.Fail(error.Value));

        await using (TvContext verifyContext2 = _contextFactory.CreateDbContext())
        {
            DomainChannel? reloaded = await verifyContext2.Channels.FindAsync(channelId);
            reloaded.ShouldNotBeNull();
            reloaded.IdleBehavior.ShouldBe(ChannelIdleBehavior.PreCache);
        }

        // 3. Transition: PreCache -> StopOnDisconnect
        UpdateChannel updateRequest3 = BuildUpdateChannelRequest(channelId, "100", "Updated Channel", ChannelIdleBehavior.StopOnDisconnect);
        Either<BaseError, ChannelViewModel> updateResult3 = await updateHandler.Handle(updateRequest3, CancellationToken.None);

        updateResult3.IsRight.ShouldBeTrue();
        updateResult3.Match(
            vm => vm.IdleBehavior.ShouldBe(ChannelIdleBehavior.StopOnDisconnect),
            error => Assert.Fail(error.Value));

        await using (TvContext verifyContext3 = _contextFactory.CreateDbContext())
        {
            DomainChannel? reloaded = await verifyContext3.Channels.FindAsync(channelId);
            reloaded.ShouldNotBeNull();
            reloaded.IdleBehavior.ShouldBe(ChannelIdleBehavior.StopOnDisconnect);
        }
    }

    private CreateChannel BuildCreateChannelRequest(string number, string name, ChannelIdleBehavior idleBehavior) =>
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
            IdleBehavior: idleBehavior,
            IsEnabled: true,
            ShowInEpg: true,
            Mode: ChannelMode.Television);

    private UpdateChannel BuildUpdateChannelRequest(int channelId, string number, string name, ChannelIdleBehavior idleBehavior) =>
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
            IdleBehavior: idleBehavior,
            IsEnabled: true,
            ShowInEpg: true,
            Mode: ChannelMode.Television);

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
