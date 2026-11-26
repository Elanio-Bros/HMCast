using System;
using System.Collections.Generic;
using System.Data.Common;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using ErsatzTV.Application;
using ErsatzTV.Application.Configuration;
using ErsatzTV.Application.FFmpegProfiles;
using ErsatzTV.Application.HDHR;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.FFmpeg.Engine.OutputFormat;
using ErsatzTV.Infrastructure;
using ErsatzTV.Infrastructure.Data;
using ErsatzTV.Infrastructure.Data.Repositories;
using LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NUnit.Framework;
using Serilog.Events;
using Shouldly;

namespace ErsatzTV.Tests.Settings;

[TestFixture]
public class SettingsTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private IConfigElementRepository _configElementRepository;
    private IChannelRepository _channelRepository;
    private IPlayoutRepository _playoutRepository;
    private System.Threading.Channels.Channel<IBackgroundServiceRequest> _channel;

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

        _configElementRepository = new ConfigElementRepository(_contextFactory);
        _channelRepository = new ChannelRepository(_contextFactory);
        _playoutRepository = new PlayoutRepository(_contextFactory);
        _channel = System.Threading.Channels.Channel.CreateUnbounded<IBackgroundServiceRequest>();
    }

    [TearDown]
    public async Task TearDown()
    {
        await _connection.CloseAsync();
        await _connection.DisposeAsync();
    }

    [Test]
    public async Task HDHR_GetAndSetTunerCount_ShouldSucceed()
    {
        var getHandler = new GetHDHRTunerCountHandler(_configElementRepository);
        int initialTunerCount = await getHandler.Handle(new GetHDHRTunerCount(), CancellationToken.None);
        initialTunerCount.ShouldBe(2);

        var updateHandler = new UpdateHDHRTunerCountHandler(_configElementRepository);
        Either<BaseError, Unit> updateResult = await updateHandler.Handle(new UpdateHDHRTunerCount(6), CancellationToken.None);
        updateResult.IsRight.ShouldBeTrue();

        int updatedTunerCount = await getHandler.Handle(new GetHDHRTunerCount(), CancellationToken.None);
        updatedTunerCount.ShouldBe(6);
    }

    [Test]
    public async Task HDHR_UpdateInvalidTunerCount_ShouldFail()
    {
        var updateHandler = new UpdateHDHRTunerCountHandler(_configElementRepository);
        Either<BaseError, Unit> updateResult = await updateHandler.Handle(new UpdateHDHRTunerCount(0), CancellationToken.None);
        updateResult.IsLeft.ShouldBeTrue();
    }

    [Test]
    public async Task HDHR_GetUuid_ShouldGenerateAndPersistUuid()
    {
        var getUuidHandler = new GetHDHRUUIDHandler(_configElementRepository);
        Guid uuid1 = await getUuidHandler.Handle(new GetHDHRUUID(), CancellationToken.None);
        uuid1.ShouldNotBe(Guid.Empty);

        Guid uuid2 = await getUuidHandler.Handle(new GetHDHRUUID(), CancellationToken.None);
        uuid2.ShouldBe(uuid1);
    }

    [Test]
    public async Task Scanner_GetAndSetRefreshInterval_ShouldSucceed()
    {
        var getHandler = new GetLibraryRefreshIntervalHandler(_configElementRepository);
        int initialInterval = await getHandler.Handle(new GetLibraryRefreshInterval(), CancellationToken.None);
        initialInterval.ShouldBe(6);

        var updateHandler = new UpdateLibraryRefreshIntervalHandler(_configElementRepository);
        Either<BaseError, Unit> updateResult = await updateHandler.Handle(new UpdateLibraryRefreshInterval(12), CancellationToken.None);
        updateResult.IsRight.ShouldBeTrue();

        int updatedInterval = await getHandler.Handle(new GetLibraryRefreshInterval(), CancellationToken.None);
        updatedInterval.ShouldBe(12);
    }

    [Test]
    public async Task Scanner_UpdateInvalidRefreshInterval_ShouldFail()
    {
        var updateHandler = new UpdateLibraryRefreshIntervalHandler(_configElementRepository);
        Either<BaseError, Unit> negativeResult = await updateHandler.Handle(new UpdateLibraryRefreshInterval(-1), CancellationToken.None);
        negativeResult.IsLeft.ShouldBeTrue();

        Either<BaseError, Unit> tooLargeResult = await updateHandler.Handle(new UpdateLibraryRefreshInterval(1_000_000), CancellationToken.None);
        tooLargeResult.IsLeft.ShouldBeTrue();
    }

    [Test]
    public async Task UI_GetAndSetUiSettings_ShouldSucceed()
    {
        var getHandler = new GetUiSettingsHandler(_configElementRepository);
        UiSettingsViewModel initialSettings = await getHandler.Handle(new GetUiSettings(), CancellationToken.None);
        initialSettings.IsDarkMode.ShouldBeTrue();

        var updateHandler = new UpdateUiSettingsHandler(_configElementRepository);
        var newSettings = new UiSettingsViewModel { IsDarkMode = false, Language = "pt-BR" };
        Either<BaseError, Unit> updateResult = await updateHandler.Handle(new UpdateUiSettings(newSettings), CancellationToken.None);
        updateResult.IsRight.ShouldBeTrue();

        UiSettingsViewModel updatedSettings = await getHandler.Handle(new GetUiSettings(), CancellationToken.None);
        updatedSettings.IsDarkMode.ShouldBeFalse();
        updatedSettings.Language.ShouldBe("pt-BR");
    }

    [Test]
    public async Task Xmltv_GetAndSetXmltvSettings_ShouldSucceed()
    {
        // Playout days to build defaults to 2; update it to 7 so XMLTV can be set to 5
        await _configElementRepository.Upsert(ConfigElementKey.PlayoutDaysToBuild, 7, CancellationToken.None);

        var getHandler = new GetXmltvSettingsHandler(_configElementRepository);
        XmltvSettingsViewModel initialSettings = await getHandler.Handle(new GetXmltvSettings(), CancellationToken.None);
        initialSettings.DaysToBuild.ShouldBe(2);

        var updateHandler = new UpdateXmltvSettingsHandler(_channelRepository, _configElementRepository, _channel.Writer);
        var newSettings = new XmltvSettingsViewModel
        {
            DaysToBuild = 5,
            TimeZone = XmltvTimeZone.Utc,
            BlockBehavior = XmltvBlockBehavior.SplitTimeEvenly
        };
        Either<BaseError, Unit> updateResult = await updateHandler.Handle(new UpdateXmltvSettings(newSettings), CancellationToken.None);
        updateResult.IsRight.ShouldBeTrue();

        XmltvSettingsViewModel updatedSettings = await getHandler.Handle(new GetXmltvSettings(), CancellationToken.None);
        updatedSettings.DaysToBuild.ShouldBe(5);
        updatedSettings.TimeZone.ShouldBe(XmltvTimeZone.Utc);
        updatedSettings.BlockBehavior.ShouldBe(XmltvBlockBehavior.SplitTimeEvenly);
    }

    [Test]
    public async Task Xmltv_UpdateInvalidDaysToBuild_ShouldFail()
    {
        // When XMLTV days to build exceeds Playout days to build (2), it should fail
        var updateHandler = new UpdateXmltvSettingsHandler(_channelRepository, _configElementRepository, _channel.Writer);
        var invalidSettings = new XmltvSettingsViewModel { DaysToBuild = 10 };
        Either<BaseError, Unit> updateResult = await updateHandler.Handle(new UpdateXmltvSettings(invalidSettings), CancellationToken.None);
        updateResult.IsLeft.ShouldBeTrue();
    }

    [Test]
    public async Task Playout_GetAndSetPlayoutSettings_ShouldSucceed()
    {
        var getHandler = new GetPlayoutSettingsHandler(_configElementRepository);
        PlayoutSettingsViewModel initialSettings = await getHandler.Handle(new GetPlayoutSettings(), CancellationToken.None);
        initialSettings.DaysToBuild.ShouldBe(2);

        var updateHandler = new UpdatePlayoutSettingsHandler(_configElementRepository, _playoutRepository, _channel.Writer);
        var newSettings = new PlayoutSettingsViewModel
        {
            DaysToBuild = 4,
            SkipMissingItems = true,
            ScriptedScheduleTimeoutSeconds = 25
        };
        Either<BaseError, Unit> updateResult = await updateHandler.Handle(new UpdatePlayoutSettings(newSettings), CancellationToken.None);
        updateResult.IsRight.ShouldBeTrue();

        PlayoutSettingsViewModel updatedSettings = await getHandler.Handle(new GetPlayoutSettings(), CancellationToken.None);
        updatedSettings.DaysToBuild.ShouldBe(4);
        updatedSettings.SkipMissingItems.ShouldBeTrue();
        updatedSettings.ScriptedScheduleTimeoutSeconds.ShouldBe(25);
    }

    [Test]
    public async Task Logging_GetAndSetLoggingSettings_ShouldSucceed()
    {
        var switches = new LoggingLevelSwitches();
        var getHandler = new GetLoggingSettingsHandler(_configElementRepository);
        LoggingSettingsViewModel initialSettings = await getHandler.Handle(new GetLoggingSettings(), CancellationToken.None);
        initialSettings.DefaultMinimumLogLevel.ShouldBe(LogEventLevel.Information);

        var updateHandler = new UpdateLoggingSettingsHandler(switches, _configElementRepository);
        var newSettings = new LoggingSettingsViewModel
        {
            DefaultMinimumLogLevel = LogEventLevel.Debug,
            ScanningMinimumLogLevel = LogEventLevel.Warning,
            SchedulingMinimumLogLevel = LogEventLevel.Error,
            SearchingMinimumLogLevel = LogEventLevel.Information,
            StreamingMinimumLogLevel = LogEventLevel.Debug,
            HttpMinimumLogLevel = LogEventLevel.Warning
        };
        Either<BaseError, Unit> updateResult = await updateHandler.Handle(new UpdateLoggingSettings(newSettings), CancellationToken.None);
        updateResult.IsRight.ShouldBeTrue();

        LoggingSettingsViewModel updatedSettings = await getHandler.Handle(new GetLoggingSettings(), CancellationToken.None);
        updatedSettings.DefaultMinimumLogLevel.ShouldBe(LogEventLevel.Debug);
        updatedSettings.ScanningMinimumLogLevel.ShouldBe(LogEventLevel.Warning);
        updatedSettings.SchedulingMinimumLogLevel.ShouldBe(LogEventLevel.Error);
        updatedSettings.SearchingMinimumLogLevel.ShouldBe(LogEventLevel.Information);
        updatedSettings.StreamingMinimumLogLevel.ShouldBe(LogEventLevel.Debug);
        updatedSettings.HttpMinimumLogLevel.ShouldBe(LogEventLevel.Warning);
    }

    [Test]
    public async Task FFmpeg_GetSettings_ShouldReturnConfiguredSettings()
    {
        await _configElementRepository.Upsert(ConfigElementKey.FFmpegPath, "C:\\tools\\ffmpeg.exe", CancellationToken.None);
        await _configElementRepository.Upsert(ConfigElementKey.FFprobePath, "C:\\tools\\ffprobe.exe", CancellationToken.None);
        await _configElementRepository.Upsert(ConfigElementKey.ChannelEnginePath, "C:\\tools\\ersatztv-channel.exe", CancellationToken.None);
        await _configElementRepository.Upsert(ConfigElementKey.FFmpegDefaultProfileId, 1, CancellationToken.None);
        await _configElementRepository.Upsert(ConfigElementKey.FFmpegSaveReports, true, CancellationToken.None);
        await _configElementRepository.Upsert(ConfigElementKey.FFmpegPreferredLanguageCode, "por", CancellationToken.None);
        await _configElementRepository.Upsert(ConfigElementKey.FFmpegUseEmbeddedSubtitles, true, CancellationToken.None);
        await _configElementRepository.Upsert(ConfigElementKey.FFmpegExtractEmbeddedSubtitles, false, CancellationToken.None);

        var getHandler = new GetFFmpegSettingsHandler(_configElementRepository);
        FFmpegSettingsViewModel settings = await getHandler.Handle(new GetFFmpegSettings(), CancellationToken.None);

        settings.FFmpegPath.ShouldBe("C:\\tools\\ffmpeg.exe");
        settings.FFprobePath.ShouldBe("C:\\tools\\ffprobe.exe");
        settings.ChannelEnginePath.ShouldBe("C:\\tools\\ersatztv-channel.exe");
        settings.DefaultFFmpegProfileId.ShouldBe(1);
        settings.SaveReports.ShouldBeTrue();
        settings.PreferredAudioLanguageCode.ShouldBe("por");
        settings.UseEmbeddedSubtitles.ShouldBeTrue();
        settings.ExtractEmbeddedSubtitles.ShouldBeFalse();
    }

    [Test]
    public async Task FFmpeg_UpdateNonExistentPaths_ShouldReturnError()
    {
        var fileSystem = Substitute.For<IFileSystem>();
        fileSystem.File.Exists(Arg.Any<string>()).Returns(false);
        var updateHandler = new UpdateFFmpegSettingsHandler(_configElementRepository, fileSystem, _channel.Writer);
        var settings = new FFmpegSettingsViewModel { FFmpegPath = "/invalid/ffmpeg", FFprobePath = "/invalid/ffprobe" };
        Either<BaseError, Unit> result = await updateHandler.Handle(new UpdateFFmpegSettings(settings), CancellationToken.None);
        result.IsLeft.ShouldBeTrue();
    }

    [Test]
    public async Task FFmpeg_UpdateNonExistentChannelEnginePath_ShouldReturnError()
    {
        var fileSystem = Substitute.For<IFileSystem>();
        fileSystem.File.Exists("/invalid/ersatztv-channel").Returns(false);
        var updateHandler = new UpdateFFmpegSettingsHandler(_configElementRepository, fileSystem, _channel.Writer);
        var settings = new FFmpegSettingsViewModel
        {
            FFmpegPath = "/invalid/ffmpeg",
            FFprobePath = "/invalid/ffprobe",
            ChannelEnginePath = "/invalid/ersatztv-channel"
        };

        Either<BaseError, Unit> result = await updateHandler.Handle(new UpdateFFmpegSettings(settings), CancellationToken.None);
        result.IsLeft.ShouldBeTrue();
        result.LeftToSeq().Head().Value.ShouldContain("Channel engine path does not exist");
    }

    [Test]
    public async Task FFmpeg_UpdateValidChannelEnginePath_ShouldPersistAndClearWhenEmpty()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"hmcast-settings-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            bool isWindows = OperatingSystem.IsWindows();
            string ext = isWindows ? ".cmd" : ".sh";
            string fakeFfmpeg = Path.Combine(tempDir, $"ffmpeg{ext}");
            string fakeFfprobe = Path.Combine(tempDir, $"ffprobe{ext}");
            string fakeEngine = Path.Combine(tempDir, isWindows ? "ersatztv-channel.exe" : "ersatztv-channel");

            if (isWindows)
            {
                await File.WriteAllTextAsync(fakeFfmpeg, "@echo off\r\necho ffmpeg version 7.0\r\n");
                await File.WriteAllTextAsync(fakeFfprobe, "@echo off\r\necho ffprobe version 7.0\r\n");
            }
            else
            {
                await File.WriteAllTextAsync(fakeFfmpeg, "#!/bin/sh\necho 'ffmpeg version 7.0'\n");
                await File.WriteAllTextAsync(fakeFfprobe, "#!/bin/sh\necho 'ffprobe version 7.0'\n");
                File.SetUnixFileMode(fakeFfmpeg, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                File.SetUnixFileMode(fakeFfprobe, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            await File.WriteAllTextAsync(fakeEngine, "dummy-engine");

            var fileSystem = Substitute.For<IFileSystem>();
            fileSystem.File.Exists(fakeFfmpeg).Returns(true);
            fileSystem.File.Exists(fakeFfprobe).Returns(true);
            fileSystem.File.Exists(fakeEngine).Returns(true);

            var updateHandler = new UpdateFFmpegSettingsHandler(_configElementRepository, fileSystem, _channel.Writer);
            var getHandler = new GetFFmpegSettingsHandler(_configElementRepository);

            // 1. Persistir caminho válido (com espaços extras para validar Trim)
            var settingsWithEngine = new FFmpegSettingsViewModel
            {
                FFmpegPath = fakeFfmpeg,
                FFprobePath = fakeFfprobe,
                ChannelEnginePath = $"  {fakeEngine}  ",
                PreferredAudioLanguageCode = "eng",
                HlsSegmenterIdleTimeout = 60,
                InitialSegmentCount = 1
            };

            Either<BaseError, Unit> saveResult =
                await updateHandler.Handle(new UpdateFFmpegSettings(settingsWithEngine), CancellationToken.None);
            saveResult.IsRight.ShouldBeTrue();

            FFmpegSettingsViewModel loaded =
                await getHandler.Handle(new GetFFmpegSettings(), CancellationToken.None);
            loaded.ChannelEnginePath.ShouldBe(fakeEngine);

            // 2. Limpar ChannelEnginePath (vazio/null) -> remove a chave do banco
            var settingsWithoutEngine = new FFmpegSettingsViewModel
            {
                FFmpegPath = fakeFfmpeg,
                FFprobePath = fakeFfprobe,
                ChannelEnginePath = string.Empty,
                PreferredAudioLanguageCode = "eng",
                HlsSegmenterIdleTimeout = 60,
                InitialSegmentCount = 1
            };

            Either<BaseError, Unit> clearResult =
                await updateHandler.Handle(new UpdateFFmpegSettings(settingsWithoutEngine), CancellationToken.None);
            clearResult.IsRight.ShouldBeTrue();

            Option<string> persistedAfterClear =
                await _configElementRepository.GetValue<string>(ConfigElementKey.ChannelEnginePath, CancellationToken.None);
            persistedAfterClear.IsNone.ShouldBeTrue();

            FFmpegSettingsViewModel loadedAfterClear =
                await getHandler.Handle(new GetFFmpegSettings(), CancellationToken.None);
            loadedAfterClear.ChannelEnginePath.ShouldBeNull();
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }

    [Test]
    public void OldSettingsRoutes_ShouldNotExistInAnyRazorFile()
    {
        string[] oldRoutes =
        [
            "/settings/ffmpeg",
            "/settings/hdhr",
            "/settings/logging",
            "/settings/playout",
            "/settings/scanner",
            "/settings/ui",
            "/settings/xmltv"
        ];

        // Locate ErsatzTV pages directory
        string baseDir = TestContext.CurrentContext.TestDirectory;
        // Search upwards to find HMCast/ErsatzTV
        string currentDir = baseDir;
        string? ersatzTvDir = null;
        for (int i = 0; i < 6; i++)
        {
            string candidate = Path.Combine(currentDir, "ErsatzTV");
            if (Directory.Exists(candidate) && File.Exists(Path.Combine(candidate, "ErsatzTV.csproj")))
            {
                ersatzTvDir = candidate;
                break;
            }

            DirectoryInfo? parent = Directory.GetParent(currentDir);
            if (parent == null) break;
            currentDir = parent.FullName;
        }

        ersatzTvDir.ShouldNotBeNull("Could not find ErsatzTV project directory");

        string[] razorFiles = Directory.GetFiles(ersatzTvDir, "*.razor", SearchOption.AllDirectories);
        razorFiles.Length.ShouldBeGreaterThan(0);

        foreach (string file in razorFiles)
        {
            string content = File.ReadAllText(file);
            foreach (string route in oldRoutes)
            {
                content.Contains(route, StringComparison.OrdinalIgnoreCase)
                    .ShouldBeFalse($"File {Path.GetFileName(file)} contains deleted route '{route}'");
            }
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
