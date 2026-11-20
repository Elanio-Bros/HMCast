using System.Data.Common;
using System.Threading.Channels;
using ErsatzTV.Application;
using ErsatzTV.Application.FFmpegProfiles;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.FFmpeg.Engine;
using ErsatzTV.Core.Interfaces.Search;
using ErsatzTV.Core.FFmpeg.Engine.Format;
using ErsatzTV.Infrastructure;
using ErsatzTV.Infrastructure.Data;
using LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NUnit.Framework;
using Shouldly;
using ErsatzTV.Core.FFmpeg;

namespace ErsatzTV.Tests.FFmpeg;

[TestFixture]
public class FFmpegProfileHandlerTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private ChannelWriter<IBackgroundServiceRequest> _channelWriter;
    private ISearchTargets _searchTargets;
    private int _resolutionId;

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
        await dbContext.Resolutions.AddAsync(resolution);
        await dbContext.SaveChangesAsync();

        _resolutionId = resolution.Id;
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
    public async Task Create_And_GetFFmpegProfileById_ShouldPreserve_FrameRate_GopSize_And_EncoderPreset()
    {
        var createHandler = new CreateFFmpegProfileHandler(_contextFactory, _searchTargets);
        var getByIdHandler = new GetFFmpegProfileByIdHandler(_contextFactory);

        var createCmd = new CreateFFmpegProfile(
            Name: "Test 1080p Profile",
            ThreadCount: 0,
            NormalizeAudio: true,
            NormalizeVideo: true,
            HardwareAcceleration: HardwareAccelerationKind.None,
            VaapiDisplay: null,
            VaapiDriver: VaapiDriver.Default,
            VaapiDevice: null,
            QsvExtraHardwareFrames: null,
            ResolutionId: _resolutionId,
            ScalingBehavior: ScalingBehavior.ScaleAndPad,
            PadMode: FilterMode.Software,
            VideoFormat: FFmpegProfileVideoFormat.H264,
            VideoProfile: VideoProfile.High,
            VideoPreset: "fast",
            AllowBFrames: false,
            BitDepth: FFmpegProfileBitDepth.EightBit,
            VideoBitrate: 4500,
            VideoBufferSize: 9000,
            TonemapAlgorithm: FFmpegProfileTonemapAlgorithm.Linear,
            AudioFormat: FFmpegProfileAudioFormat.Aac,
            AudioBitrate: 192,
            AudioBufferSize: 384,
            NormalizeLoudnessMode: NormalizeLoudnessMode.Off,
            TargetLoudness: null,
            AudioChannels: 2,
            AudioSampleRate: 48,
            NormalizeFramerate: true,
            NormalizeColors: true,
            DeinterlaceVideo: true,
            FrameRate: "30",
            GopSize: 60,
            EncoderPreset: "fast"
        );

        Either<BaseError, CreateFFmpegProfileResult> result = await createHandler.Handle(createCmd, CancellationToken.None);
        result.IsRight.ShouldBeTrue();

        int profileId = result.Match(s => s.FFmpegProfileId, _ => 0);
        profileId.ShouldBeGreaterThan(0);

        Option<FFmpegProfileViewModel> profile = await getByIdHandler.Handle(new GetFFmpegProfileById(profileId), CancellationToken.None);
        profile.IsSome.ShouldBeTrue();

        foreach (FFmpegProfileViewModel vm in profile)
        {
            vm.Name.ShouldBe("Test 1080p Profile");
            vm.FrameRate.ShouldBe("30");
            vm.GopSize.ShouldBe(60);
            vm.EncoderPreset.ShouldBe("fast");
            vm.VideoPreset.ShouldBe("fast");
        }
    }

    [Test]
    public async Task Update_FFmpegProfile_ShouldUpdate_And_Preserve_NewValues()
    {
        var createHandler = new CreateFFmpegProfileHandler(_contextFactory, _searchTargets);
        var updateHandler = new UpdateFFmpegProfileHandler(_channelWriter, _contextFactory, _searchTargets);
        var getByIdHandler = new GetFFmpegProfileByIdHandler(_contextFactory);

        var createCmd = new CreateFFmpegProfile(
            Name: "Initial Profile",
            ThreadCount: 0,
            NormalizeAudio: true,
            NormalizeVideo: true,
            HardwareAcceleration: HardwareAccelerationKind.None,
            VaapiDisplay: null,
            VaapiDriver: VaapiDriver.Default,
            VaapiDevice: null,
            QsvExtraHardwareFrames: null,
            ResolutionId: _resolutionId,
            ScalingBehavior: ScalingBehavior.ScaleAndPad,
            PadMode: FilterMode.Software,
            VideoFormat: FFmpegProfileVideoFormat.H264,
            VideoProfile: VideoProfile.High,
            VideoPreset: "fast",
            AllowBFrames: false,
            BitDepth: FFmpegProfileBitDepth.EightBit,
            VideoBitrate: 4500,
            VideoBufferSize: 9000,
            TonemapAlgorithm: FFmpegProfileTonemapAlgorithm.Linear,
            AudioFormat: FFmpegProfileAudioFormat.Aac,
            AudioBitrate: 192,
            AudioBufferSize: 384,
            NormalizeLoudnessMode: NormalizeLoudnessMode.Off,
            TargetLoudness: null,
            AudioChannels: 2,
            AudioSampleRate: 48,
            NormalizeFramerate: true,
            NormalizeColors: true,
            DeinterlaceVideo: true,
            FrameRate: "30",
            GopSize: 60,
            EncoderPreset: "fast"
        );

        Either<BaseError, CreateFFmpegProfileResult> createResult = await createHandler.Handle(createCmd, CancellationToken.None);
        createResult.IsRight.ShouldBeTrue();
        int profileId = createResult.Match(s => s.FFmpegProfileId, _ => 0);

        var updateCmd = new UpdateFFmpegProfile(
            FFmpegProfileId: profileId,
            Name: "Updated Profile",
            ThreadCount: 4,
            NormalizeAudio: true,
            NormalizeVideo: true,
            HardwareAcceleration: HardwareAccelerationKind.None,
            VaapiDisplay: null,
            VaapiDriver: VaapiDriver.Default,
            VaapiDevice: null,
            QsvExtraHardwareFrames: null,
            ResolutionId: _resolutionId,
            ScalingBehavior: ScalingBehavior.ScaleAndPad,
            PadMode: FilterMode.Software,
            VideoFormat: FFmpegProfileVideoFormat.H264,
            VideoProfile: VideoProfile.High,
            VideoPreset: "veryfast",
            AllowBFrames: false,
            BitDepth: FFmpegProfileBitDepth.EightBit,
            VideoBitrate: 6000,
            VideoBufferSize: 12000,
            TonemapAlgorithm: FFmpegProfileTonemapAlgorithm.Linear,
            AudioFormat: FFmpegProfileAudioFormat.Aac,
            AudioBitrate: 256,
            AudioBufferSize: 512,
            NormalizeLoudnessMode: NormalizeLoudnessMode.Off,
            TargetLoudness: null,
            AudioChannels: 2,
            AudioSampleRate: 48,
            NormalizeFramerate: true,
            NormalizeColors: true,
            DeinterlaceVideo: true,
            FrameRate: "60",
            GopSize: 120,
            EncoderPreset: "veryfast"
        );

        Either<BaseError, UpdateFFmpegProfileResult> updateResult = await updateHandler.Handle(updateCmd, CancellationToken.None);
        updateResult.IsRight.ShouldBeTrue();

        Option<FFmpegProfileViewModel> profile = await getByIdHandler.Handle(new GetFFmpegProfileById(profileId), CancellationToken.None);
        profile.IsSome.ShouldBeTrue();

        foreach (FFmpegProfileViewModel vm in profile)
        {
            vm.Name.ShouldBe("Updated Profile");
            vm.ThreadCount.ShouldBe(4);
            vm.FrameRate.ShouldBe("60");
            vm.GopSize.ShouldBe(120);
            vm.EncoderPreset.ShouldBe("veryfast");
            vm.VideoPreset.ShouldBe("veryfast");
        }
    }

    [Test]
    public async Task GetAllFFmpegProfiles_ShouldReturn_AllSeededProfiles()
    {
        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            await DbInitializer.Initialize(db, CancellationToken.None);
        }

        var getAllHandler = new GetAllFFmpegProfilesHandler(_contextFactory);
        List<FFmpegProfileViewModel> profiles = await getAllHandler.Handle(new GetAllFFmpegProfiles(), CancellationToken.None);

        profiles.Count.ShouldBe(4);
        profiles.Any(p => p.Name == "1080p FHD").ShouldBeTrue();
        profiles.Any(p => p.Name == "720p HD").ShouldBeTrue();
        profiles.Any(p => p.Name == "480p SD").ShouldBeTrue();
        profiles.Any(p => p.Name == "Rádio Web").ShouldBeTrue();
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
