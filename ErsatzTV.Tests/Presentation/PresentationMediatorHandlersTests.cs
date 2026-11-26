using System.Threading.Channels;
using ErsatzTV.Application;
using ErsatzTV.Application.Channels;
using ErsatzTV.Application.Emby;
using ErsatzTV.Application.FFmpegProfiles;
using ErsatzTV.Application.Health;
using ErsatzTV.Application.Jellyfin;
using ErsatzTV.Application.Libraries;
using ErsatzTV.Application.Locking;
using ErsatzTV.Application.MediaSources;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Application.Plex;
using ErsatzTV.Application.Scheduling;
using ErsatzTV.Application.Troubleshooting;
using ErsatzTV.Core;
using ErsatzTV.Core.Emby;
using ErsatzTV.Core.Interfaces.Emby;
using ErsatzTV.Core.Interfaces.FFmpeg;
using ErsatzTV.Core.Interfaces.GitHub;
using ErsatzTV.Core.Interfaces.Jellyfin;
using ErsatzTV.Core.Interfaces.Locking;
using ErsatzTV.Core.Interfaces.Metadata;
using ErsatzTV.Core.Interfaces.Plex;
using ErsatzTV.Core.Interfaces.Scheduling;
using ErsatzTV.Core.Jellyfin;
using ErsatzTV.Core.Plex;
using ErsatzTV.Core.Scheduling;
using LanguageExt;
using MediatR;
using Microsoft.Extensions.Caching.Memory;
using NSubstitute;
using NUnit.Framework;
using Shouldly;
using Testably.Abstractions.Testing;
using Unit = LanguageExt.Unit;

namespace ErsatzTV.Tests.Presentation;

[TestFixture]
public class PresentationMediatorHandlersTests
{
    [Test]
    public async Task GetEntityLockStateQuery_Should_Delegate_All_Kinds_To_IEntityLocker()
    {
        IEntityLocker locker = Substitute.For<IEntityLocker>();
        locker.IsPlayoutLocked(10).Returns(true);
        locker.IsLibraryLocked(20).Returns(true);
        locker.IsPlexLocked().Returns(true);
        locker.AreEmbyCollectionsLocked().Returns(true);
        locker.AreJellyfinCollectionsLocked().Returns(true);
        locker.ArePlexCollectionsLocked().Returns(true);
        locker.IsTroubleshootingPlaybackLocked().Returns(true);

        var handler = new GetEntityLockStateQueryHandler(locker);

        (await handler.Handle(new GetEntityLockStateQuery(EntityLockKind.Playout, 10), CancellationToken.None)).ShouldBeTrue();
        (await handler.Handle(new GetEntityLockStateQuery(EntityLockKind.Playout, 99), CancellationToken.None)).ShouldBeFalse();
        (await handler.Handle(new GetEntityLockStateQuery(EntityLockKind.Library, 20), CancellationToken.None)).ShouldBeTrue();
        (await handler.Handle(new GetEntityLockStateQuery(EntityLockKind.Plex), CancellationToken.None)).ShouldBeTrue();
        (await handler.Handle(new GetEntityLockStateQuery(EntityLockKind.EmbyCollections), CancellationToken.None)).ShouldBeTrue();
        (await handler.Handle(new GetEntityLockStateQuery(EntityLockKind.JellyfinCollections), CancellationToken.None)).ShouldBeTrue();
        (await handler.Handle(new GetEntityLockStateQuery(EntityLockKind.PlexCollections), CancellationToken.None)).ShouldBeTrue();
        (await handler.Handle(new GetEntityLockStateQuery(EntityLockKind.TroubleshootingPlayback), CancellationToken.None)).ShouldBeTrue();
    }

    [Test]
    public async Task GetLockedPlayoutsQuery_Should_Return_Only_Locked_Ids()
    {
        IEntityLocker locker = Substitute.For<IEntityLocker>();
        locker.IsPlayoutLocked(1).Returns(true);
        locker.IsPlayoutLocked(2).Returns(false);
        locker.IsPlayoutLocked(3).Returns(true);

        var handler = new GetLockedPlayoutsQueryHandler(locker);
        System.Collections.Generic.HashSet<int> result = await handler.Handle(new GetLockedPlayoutsQuery([1, 2, 3]), CancellationToken.None);

        result.ShouldBe([1, 3], ignoreOrder: true);
    }

    [Test]
    public async Task TriggerPlayoutRebuildCommand_Should_Enqueue_BuildPlayout_Reset()
    {
        var channel = Channel.CreateUnbounded<IBackgroundServiceRequest>();
        var handler = new TriggerPlayoutRebuildCommandHandler(channel.Writer);

        await handler.Handle(new TriggerPlayoutRebuildCommand(42), CancellationToken.None);

        channel.Reader.TryRead(out IBackgroundServiceRequest? request).ShouldBeTrue();
        var build = request.ShouldBeOfType<BuildPlayout>();
        build.PlayoutId.ShouldBe(42);
        build.Mode.ShouldBe(PlayoutBuildMode.Reset);
    }

    [Test]
    public async Task TriggerScannerCommand_Should_Enqueue_Local_And_Respect_Lock()
    {
        var channel = Channel.CreateUnbounded<IScannerBackgroundServiceRequest>();
        IEntityLocker locker = Substitute.For<IEntityLocker>();
        locker.LockLibrary(5).Returns(true);
        locker.LockLibrary(6).Returns(false);

        var handler = new TriggerScannerCommandHandler(channel.Writer, locker);

        (await handler.Handle(new TriggerScannerCommand(ScannerActionKind.ScanLocalLibrary, LibraryId: 5, DeepScan: true), CancellationToken.None))
            .ShouldBeTrue();
        (await handler.Handle(new TriggerScannerCommand(ScannerActionKind.ScanLocalLibrary, LibraryId: 6, DeepScan: false), CancellationToken.None))
            .ShouldBeFalse();

        channel.Reader.TryRead(out IScannerBackgroundServiceRequest? msg).ShouldBeTrue();
        var scan = msg.ShouldBeOfType<ForceScanLocalLibrary>();
        scan.LibraryId.ShouldBe(5);
        scan.ForceScan.ShouldBeTrue();
        channel.Reader.TryRead(out _).ShouldBeFalse();
    }

    [Test]
    public async Task TriggerScannerCommand_Should_Enqueue_Remote_Synchronizations()
    {
        var channel = Channel.CreateUnbounded<IScannerBackgroundServiceRequest>();
        IEntityLocker locker = Substitute.For<IEntityLocker>();
        locker.LockEmbyCollections().Returns(true);
        locker.LockJellyfinCollections().Returns(true);
        locker.LockPlexCollections().Returns(true);

        var handler = new TriggerScannerCommandHandler(channel.Writer, locker);

        await handler.Handle(new TriggerScannerCommand(ScannerActionKind.SynchronizeEmbyLibraryIfNeeded, MediaSourceId: 1, LibraryId: 2), CancellationToken.None);
        await handler.Handle(new TriggerScannerCommand(ScannerActionKind.SynchronizeJellyfinLibraryIfNeeded, MediaSourceId: 3, LibraryId: 4), CancellationToken.None);
        await handler.Handle(new TriggerScannerCommand(ScannerActionKind.SynchronizePlexLibraryIfNeeded, MediaSourceId: 5, LibraryId: 6), CancellationToken.None);
        await handler.Handle(new TriggerScannerCommand(ScannerActionKind.SynchronizeEmbyCollections, MediaSourceId: 1, DeepScan: true), CancellationToken.None);
        await handler.Handle(new TriggerScannerCommand(ScannerActionKind.SynchronizeJellyfinCollections, MediaSourceId: 3, DeepScan: false), CancellationToken.None);
        await handler.Handle(new TriggerScannerCommand(ScannerActionKind.SynchronizePlexCollections, MediaSourceId: 5, DeepScan: true), CancellationToken.None);

        var requests = new List<IScannerBackgroundServiceRequest>();
        while (channel.Reader.TryRead(out IScannerBackgroundServiceRequest? item))
        {
            requests.Add(item);
        }

        requests.ShouldContain(r => r is SynchronizeEmbyLibraries);
        requests.ShouldContain(r => r is SynchronizeEmbyLibraryByIdIfNeeded);
        requests.ShouldContain(r => r is SynchronizeJellyfinLibraries);
        requests.ShouldContain(r => r is SynchronizeJellyfinLibraryByIdIfNeeded);
        requests.ShouldContain(r => r is SynchronizePlexLibraryByIdIfNeeded);
        requests.ShouldContain(r => r is SynchronizePlexNetworks);
        requests.ShouldContain(r => r is SynchronizeEmbyCollections);
        requests.ShouldContain(r => r is SynchronizeJellyfinCollections);
        requests.ShouldContain(r => r is SynchronizePlexCollections);
    }

    [Test]
    public async Task GetLibrariesLockAndProgressQuery_Should_Return_Locks_And_Progress()
    {
        IEntityLocker locker = Substitute.For<IEntityLocker>();
        locker.IsLibraryLocked(1).Returns(true);
        locker.IsLibraryLocked(2).Returns(false);
        locker.AreEmbyCollectionsLocked().Returns(true);

        IScannerProxyService scannerProxy = Substitute.For<IScannerProxyService>();
        scannerProxy.GetProgress(1).Returns(Option<decimal>.Some(0.45m));
        scannerProxy.GetProgress(2).Returns(Option<decimal>.None);

        var handler = new GetLibrariesLockAndProgressQueryHandler(locker, scannerProxy);
        LibrariesLockAndProgressResult result = await handler.Handle(
            new GetLibrariesLockAndProgressQuery([1, 2]),
            CancellationToken.None);

        result.LockedLibraryIds.ShouldBe([1]);
        result.ProgressByLibrary[1].ShouldBe(45);
        result.ProgressByLibrary[2].ShouldBe(0);
        result.AreEmbyCollectionsLocked.ShouldBeTrue();
        result.AreJellyfinCollectionsLocked.ShouldBeFalse();
        result.ArePlexCollectionsLocked.ShouldBeFalse();
    }

    [Test]
    public async Task GetMediaSourceAuthorizedQuery_Should_Check_SecretStores()
    {
        IEmbySecretStore emby = Substitute.For<IEmbySecretStore>();
        emby.ReadSecrets().Returns(new EmbySecrets { Address = "http://emby", ApiKey = "key" });

        IJellyfinSecretStore jellyfin = Substitute.For<IJellyfinSecretStore>();
        jellyfin.ReadSecrets().Returns(new JellyfinSecrets { Address = "", ApiKey = "" });

        IPlexSecretStore plex = Substitute.For<IPlexSecretStore>();
        plex.GetUserAuthTokens().Returns(new List<PlexUserAuthToken> { new("u", "t") });

        var handler = new GetMediaSourceAuthorizedQueryHandler(emby, jellyfin, plex);

        (await handler.Handle(new GetMediaSourceAuthorizedQuery(MediaSourceAuthKind.Emby), CancellationToken.None)).ShouldBeTrue();
        (await handler.Handle(new GetMediaSourceAuthorizedQuery(MediaSourceAuthKind.Jellyfin), CancellationToken.None)).ShouldBeFalse();
        (await handler.Handle(new GetMediaSourceAuthorizedQuery(MediaSourceAuthKind.Plex), CancellationToken.None)).ShouldBeTrue();
    }

    [Test]
    public async Task PlexLockCommands_Should_Manage_Lock_And_Delegate_To_Mediator()
    {
        IEntityLocker locker = Substitute.For<IEntityLocker>();
        IMediator mediator = Substitute.For<IMediator>();

        locker.LockPlex().Returns(true);
        mediator.Send(Arg.Any<StartPlexPinFlow>(), Arg.Any<CancellationToken>())
            .Returns(Either<BaseError, string>.Left(BaseError.New("auth failed")));

        var startHandler = new StartPlexAuthWithLockCommandHandler(locker, mediator);
        Either<BaseError, string> authResult = await startHandler.Handle(new StartPlexAuthWithLockCommand(true), CancellationToken.None);

        authResult.IsLeft.ShouldBeTrue();
        locker.Received(1).UnlockPlex();

        var signOutHandler = new SignOutOfPlexWithLockCommandHandler(locker, mediator);
        (await signOutHandler.Handle(new SignOutOfPlexWithLockCommand(), CancellationToken.None)).ShouldBeTrue();
        await mediator.Received(1).Send(Arg.Any<SignOutOfPlex>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ChannelSessionHandlers_Should_Query_Active_And_Reevaluate()
    {
        IFFmpegSegmenterService segmenter = Substitute.For<IFFmpegSegmenterService>();
        segmenter.IsActive("1").Returns(true);
        segmenter.IsActive("2").Returns(false);

        var queryHandler = new GetActiveChannelSessionsQueryHandler(segmenter);
        System.Collections.Generic.HashSet<string> active = await queryHandler.Handle(new GetActiveChannelSessionsQuery(["1", "2"]), CancellationToken.None);
        active.ShouldBe(["1"]);

        var cmdHandler = new ReevaluateChannelCommandHandler(segmenter);
        await cmdHandler.Handle(new ReevaluateChannelCommand("1"), CancellationToken.None);
        await segmenter.Received(1).ReevaluateChannel("1", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task GetSystemHealthStatusQuery_Should_Return_Startup_State_And_Cached_Notes()
    {
        using var startup = new SystemStartup();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        IGitHubApiClient github = Substitute.For<IGitHubApiClient>();

        var handler = new GetSystemHealthStatusQueryHandler(startup, cache, github);

        SystemHealthStatusViewModel initial = await handler.Handle(new GetSystemHealthStatusQuery(), CancellationToken.None);
        initial.IsDatabaseReady.ShouldBeFalse();
        initial.IsSearchIndexReady.ShouldBeFalse();

        startup.DatabaseIsReady();
        startup.SearchIndexIsReady();
        cache.Set("Index.ReleaseNotesHtml", "<p>Release Notes</p>");

        SystemHealthStatusViewModel ready = await handler.Handle(new GetSystemHealthStatusQuery(), CancellationToken.None);
        ready.IsDatabaseReady.ShouldBeTrue();
        ready.IsSearchIndexReady.ShouldBeTrue();
        ready.ReleaseNotes.ShouldBe("<p>Release Notes</p>");
    }

    [Test]
    public async Task GetVaapiCapabilitiesQuery_Should_Return_Cached_Or_Default_Values()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var handler = new GetVaapiCapabilitiesQueryHandler(cache);

        VaapiCapabilitiesViewModel defaults = await handler.Handle(new GetVaapiCapabilitiesQuery(), CancellationToken.None);
        defaults.Devices.ShouldBe(["/dev/dri/renderD128"]);
        defaults.Displays.ShouldBe(["drm"]);

        cache.Set("ffmpeg.vaapi_devices", new List<string> { "/dev/dri/renderD129", "/dev/dri/renderD128" });
        cache.Set("ffmpeg.vaapi_displays", new List<string> { "x11", "drm" });

        VaapiCapabilitiesViewModel cached = await handler.Handle(new GetVaapiCapabilitiesQuery(), CancellationToken.None);
        cached.Devices.ShouldBe(["/dev/dri/renderD128", "/dev/dri/renderD129"]);
        cached.Displays.ShouldBe(["drm", "x11"]);
    }

    [Test]
    public async Task ValidateYamlScheduleCommand_Should_Return_Json_And_Messages()
    {
        ISequentialScheduleValidator validator = Substitute.For<ISequentialScheduleValidator>();
        validator.ToJson("content: []").Returns("{\"content\":[]}");
        validator.GetValidationMessages("content: []", true).Returns(new List<string> { "Warning 1" });

        var handler = new ValidateYamlScheduleCommandHandler(validator);
        YamlValidationResult result = await handler.Handle(
            new ValidateYamlScheduleCommand("content: []", true),
            CancellationToken.None);

        result.JsonText.ShouldBe("{\"content\":[]}");
        result.Messages.ShouldBe(["Warning 1"]);
    }

    [Test]
    public async Task GetTroubleshootingFileQuery_Should_Read_File_When_Present()
    {
        var fs = new MockFileSystem();
        string logPath = Path.Combine(FileSystemLayout.TranscodeTroubleshootingFolder, "logs.txt");
        fs.Directory.CreateDirectory(FileSystemLayout.TranscodeTroubleshootingFolder);
        await fs.File.WriteAllTextAsync(logPath, "ffmpeg log output");

        var handler = new GetTroubleshootingFileQueryHandler(fs);

        Option<string> found = await handler.Handle(new GetTroubleshootingFileQuery("logs.txt"), CancellationToken.None);
        found.IsSome.ShouldBeTrue();
        found.IfNone(string.Empty).ShouldBe("ffmpeg log output");

        Option<string> missing = await handler.Handle(new GetTroubleshootingFileQuery("missing.txt"), CancellationToken.None);
        missing.IsNone.ShouldBeTrue();
    }
}
