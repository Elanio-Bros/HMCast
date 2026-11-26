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
using ErsatzTV.Application.Playouts;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Scheduling;
using ErsatzTV.Infrastructure;
using ErsatzTV.Infrastructure.Data;
using LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Shouldly;
using Channel = ErsatzTV.Core.Domain.Channel;

namespace ErsatzTV.Tests.Playouts;

[TestFixture]
public class UniversalPlayoutPlaybackTabTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private Channel<IBackgroundServiceRequest> _workerChannel;

    private Channel _testChannel;
    private LocalLibrary _testLibrary;
    private ScreenLayout _testScreenLayout;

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
            Number = "10.1",
            Name = "Canal Aba Reprodução",
            FFmpegProfileId = 1,
            PlayoutMode = ChannelPlayoutMode.Continuous,
            Mode = ChannelMode.Television
        };
        await dbContext.Channels.AddAsync(_testChannel);

        var mediaSource = new LocalMediaSource { Id = 1 };
        await dbContext.LocalMediaSources.AddAsync(mediaSource);

        var libPath = new LibraryPath { Id = 1, LibraryId = 10, Path = "/media/tv" };
        _testLibrary = new LocalLibrary
        {
            Id = 10,
            Name = "Biblioteca Séries",
            MediaKind = LibraryMediaKind.Shows,
            MediaSourceId = 1,
            Paths = new List<LibraryPath> { libPath }
        };
        await dbContext.LocalLibraries.AddAsync(_testLibrary);

        _testScreenLayout = new ScreenLayout
        {
            Id = 1,
            Name = "Layout Teste",
            Elements = new List<ScreenLayoutElement>()
        };
        await dbContext.ScreenLayouts.AddAsync(_testScreenLayout);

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

    [TestCase(ProgramScheduleSourceKind.Schedule, false, false)]
    [TestCase(ProgramScheduleSourceKind.MediaItem, true, false)]
    [TestCase(ProgramScheduleSourceKind.Playlist, true, true)]
    [TestCase(ProgramScheduleSourceKind.Library, true, true)]
    [TestCase(ProgramScheduleSourceKind.Folder, true, true)]
    [TestCase(ProgramScheduleSourceKind.Collection, true, true)]
    public void PlayoutPlaybackVisibility_Should_Match_D17_Rules_For_All_6_Sources(
        ProgramScheduleSourceKind sourceKind,
        bool expectedDeliveryVisible,
        bool expectedPlaybackOrderVisible)
    {
        bool delivery = PlayoutPlaybackVisibility.IsDeliveryVisible(sourceKind);
        bool playbackOrder = PlayoutPlaybackVisibility.IsPlaybackOrderVisible(sourceKind);
        (bool d, bool p) = PlayoutPlaybackVisibility.GetVisibility(sourceKind);

        delivery.ShouldBe(expectedDeliveryVisible);
        playbackOrder.ShouldBe(expectedPlaybackOrderVisible);
        d.ShouldBe(expectedDeliveryVisible);
        p.ShouldBe(expectedPlaybackOrderVisible);
    }

    [Test]
    public async Task Create_UniversalPlayout_Should_Persist_All_Playback_Tab_Fields()
    {
        var createHandler = new CreateUniversalPlayoutHandler(
            _workerChannel.Writer,
            new ErsatzTV.Infrastructure.Data.Repositories.PlayoutRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ChannelRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ProgramScheduleRepository(_contextFactory));
        var getHandler = new GetUniversalPlayoutByIdHandler(
            new ErsatzTV.Infrastructure.Data.Repositories.PlayoutRepository(_contextFactory));

        var dailyRebuildTime = new TimeSpan(4, 30, 0);

        var command = new CreateUniversalPlayout(
            _testChannel.Id,
            ProgramScheduleSourceKind.Library,
            _testLibrary.Id,
            ScheduleFile: null,
            DeliveryMode: PlayoutDeliveryMode.PlayOnce,
            DaysToBuild: 5,
            ScreenLayoutId: _testScreenLayout.Id,
            CalendarMode: PlayoutCalendarMode.SempreAtivo,
            CalendarRules: new List<PlayoutCalendarRuleDto>(),
            IsEnabled: false,
            PlaybackOrder: PlayoutPlaybackOrder.Aleatorio,
            WindowEndBehavior: PlayoutWindowEndBehavior.CortarNoHorario,
            DailyRebuildTime: dailyRebuildTime
        );

        var result = await createHandler.Handle(command, CancellationToken.None);
        result.IsRight.ShouldBeTrue();
        int playoutId = result.RightToSeq().Head().PlayoutId;

        Option<UniversalPlayoutViewModel> maybeVm = await getHandler.Handle(new GetUniversalPlayoutById(playoutId), CancellationToken.None);
        maybeVm.IsSome.ShouldBeTrue();

        UniversalPlayoutViewModel vm = Unwrap(maybeVm);
        vm.DeliveryMode.ShouldBe(PlayoutDeliveryMode.PlayOnce);
        vm.PlaybackOrder.ShouldBe(PlayoutPlaybackOrder.Aleatorio);
        vm.DaysToBuild.ShouldBe(5);
        vm.ScreenLayoutId.ShouldBe(_testScreenLayout.Id);
        vm.DailyRebuildTime.ShouldBe(dailyRebuildTime);
        vm.WindowEndBehavior.ShouldBe(PlayoutWindowEndBehavior.CortarNoHorario);
    }

    [Test]
    public async Task Update_UniversalPlayout_Should_Update_And_Persist_All_Playback_Tab_Fields()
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

        // 1. Cria inicialmente com valores padrão
        var createCommand = new CreateUniversalPlayout(
            _testChannel.Id,
            ProgramScheduleSourceKind.Library,
            _testLibrary.Id,
            ScheduleFile: null,
            DeliveryMode: PlayoutDeliveryMode.Loop,
            DaysToBuild: 2,
            ScreenLayoutId: null,
            CalendarMode: PlayoutCalendarMode.SempreAtivo,
            CalendarRules: new List<PlayoutCalendarRuleDto>(),
            IsEnabled: false,
            PlaybackOrder: PlayoutPlaybackOrder.Sequencial,
            WindowEndBehavior: PlayoutWindowEndBehavior.TerminarItemAtual,
            DailyRebuildTime: null
        );

        var createResult = await createHandler.Handle(createCommand, CancellationToken.None);
        createResult.IsRight.ShouldBeTrue();
        int playoutId = createResult.RightToSeq().Head().PlayoutId;

        // 2. Atualiza para novos valores da Aba Reprodução
        var newRebuildTime = new TimeSpan(2, 15, 0);
        var updateCommand = new UpdateUniversalPlayout(
            playoutId,
            ProgramScheduleSourceKind.Library,
            _testLibrary.Id,
            ScheduleFile: null,
            DeliveryMode: PlayoutDeliveryMode.PlayOnce,
            DaysToBuild: 7,
            ScreenLayoutId: _testScreenLayout.Id,
            CalendarMode: PlayoutCalendarMode.SempreAtivo,
            CalendarRules: new List<PlayoutCalendarRuleDto>(),
            IsEnabled: false,
            PlaybackOrder: PlayoutPlaybackOrder.Aleatorio,
            WindowEndBehavior: PlayoutWindowEndBehavior.CortarNoHorario,
            DailyRebuildTime: newRebuildTime
        );

        var updateResult = await updateHandler.Handle(updateCommand, CancellationToken.None);
        updateResult.IsRight.ShouldBeTrue();

        // 3. Lê novamente e confere tudo
        Option<UniversalPlayoutViewModel> maybeUpdated = await getHandler.Handle(new GetUniversalPlayoutById(playoutId), CancellationToken.None);
        maybeUpdated.IsSome.ShouldBeTrue();

        UniversalPlayoutViewModel updatedVm = Unwrap(maybeUpdated);
        updatedVm.DeliveryMode.ShouldBe(PlayoutDeliveryMode.PlayOnce);
        updatedVm.PlaybackOrder.ShouldBe(PlayoutPlaybackOrder.Aleatorio);
        updatedVm.DaysToBuild.ShouldBe(7);
        updatedVm.ScreenLayoutId.ShouldBe(_testScreenLayout.Id);
        updatedVm.DailyRebuildTime.ShouldBe(newRebuildTime);
        updatedVm.WindowEndBehavior.ShouldBe(PlayoutWindowEndBehavior.CortarNoHorario);

        // 4. Limpa o DailyRebuildTime e volta para TerminarItemAtual
        var clearRebuildTimeCommand = new UpdateUniversalPlayout(
            playoutId,
            ProgramScheduleSourceKind.Library,
            _testLibrary.Id,
            ScheduleFile: null,
            DeliveryMode: PlayoutDeliveryMode.Loop,
            DaysToBuild: 2,
            ScreenLayoutId: null,
            CalendarMode: PlayoutCalendarMode.SempreAtivo,
            CalendarRules: new List<PlayoutCalendarRuleDto>(),
            IsEnabled: false,
            PlaybackOrder: PlayoutPlaybackOrder.Sequencial,
            WindowEndBehavior: PlayoutWindowEndBehavior.TerminarItemAtual,
            DailyRebuildTime: null
        );

        var clearResult = await updateHandler.Handle(clearRebuildTimeCommand, CancellationToken.None);
        clearResult.IsRight.ShouldBeTrue();

        Option<UniversalPlayoutViewModel> maybeCleared = await getHandler.Handle(new GetUniversalPlayoutById(playoutId), CancellationToken.None);
        maybeCleared.IsSome.ShouldBeTrue();

        UniversalPlayoutViewModel clearedVm = Unwrap(maybeCleared);
        clearedVm.DeliveryMode.ShouldBe(PlayoutDeliveryMode.Loop);
        clearedVm.PlaybackOrder.ShouldBe(PlayoutPlaybackOrder.Sequencial);
        clearedVm.DaysToBuild.ShouldBe(2);
        clearedVm.ScreenLayoutId.ShouldBeNull();
        clearedVm.DailyRebuildTime.ShouldBeNull();
        clearedVm.WindowEndBehavior.ShouldBe(PlayoutWindowEndBehavior.TerminarItemAtual);
    }

    [Test]
    public void UniversalPlayoutDialog_Resx_Should_Have_Full_Key_Parity_Including_Playback_Tab_Keys()
    {
        string currentDir = TestContext.CurrentContext.TestDirectory;
        string? ersatzTvDir = null;
        for (var i = 0; i < 6; i++)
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

        ersatzTvDir.ShouldNotBeNull();

        string neutralPath = Path.Combine(ersatzTvDir, "Locals", "Shared", "UniversalPlayoutDialog.resx");
        string ptBrPath = Path.Combine(ersatzTvDir, "Locals", "Shared", "UniversalPlayoutDialog.pt-br.resx");

        File.Exists(neutralPath).ShouldBeTrue();
        File.Exists(ptBrPath).ShouldBeTrue();

        XDocument neutralDoc = XDocument.Load(neutralPath);
        XDocument ptBrDoc = XDocument.Load(ptBrPath);

        var neutralKeys = neutralDoc.Root!.Elements("data")
            .Select(e => e.Attribute("name")!.Value)
            .ToHashSet();

        var ptBrKeys = ptBrDoc.Root!.Elements("data")
            .Select(e => e.Attribute("name")!.Value)
            .ToHashSet();

        // Paridade 100%
        neutralKeys.ShouldBe(ptBrKeys);

        // Chaves específicas da Aba Reprodução
        neutralKeys.ShouldContain("Label_DeliveryMode");
        neutralKeys.ShouldContain("Delivery_Loop");
        neutralKeys.ShouldContain("Delivery_PlayOnce");
        neutralKeys.ShouldContain("Label_PlaybackOrder");
        neutralKeys.ShouldContain("PlaybackOrder_Sequencial");
        neutralKeys.ShouldContain("PlaybackOrder_Aleatorio");
        neutralKeys.ShouldContain("Label_DaysToBuild");
        neutralKeys.ShouldContain("Label_ScreenLayout");
        neutralKeys.ShouldContain("Option_DefaultLayout");
        neutralKeys.ShouldContain("Label_DailyRebuildTime");
        neutralKeys.ShouldContain("Label_WindowEndBehavior");
        neutralKeys.ShouldContain("WindowEnd_CortarNoHorario");
        neutralKeys.ShouldContain("WindowEnd_TerminarItemAtual");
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
