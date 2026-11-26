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
public class UniversalPlayoutExhibitionTabTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private Channel<IBackgroundServiceRequest> _workerChannel;

    private Channel _testChannel;
    private LocalLibrary _testLibrary;
    private ProgramSchedule _testSchedule;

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
            Name = "Canal Exibição",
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
            Name = "Biblioteca Exibição",
            MediaKind = LibraryMediaKind.Shows,
            MediaSourceId = 1,
            Paths = new List<LibraryPath> { libPath }
        };
        await dbContext.LocalLibraries.AddAsync(_testLibrary);

        _testSchedule = new ProgramSchedule
        {
            Id = 20,
            Name = "Grade Programação Exibição"
        };
        await dbContext.ProgramSchedules.AddAsync(_testSchedule);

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
    public async Task Create_And_GetById_SempreAtivo_WithDailyWindow_Should_Persist_And_Restore()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var createHandler = new CreateUniversalPlayoutHandler(
            _workerChannel.Writer,
            new ErsatzTV.Infrastructure.Data.Repositories.PlayoutRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ChannelRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ProgramScheduleRepository(_contextFactory));
        var getByIdHandler = new GetUniversalPlayoutByIdHandler(
            new ErsatzTV.Infrastructure.Data.Repositories.PlayoutRepository(_contextFactory));

        var dailyStart = new TimeSpan(14, 30, 0);
        var dailyEnd = new TimeSpan(18, 0, 0);

        var createCmd = new CreateUniversalPlayout(
            ChannelId: _testChannel.Id,
            SourceKind: ProgramScheduleSourceKind.Library,
            SourceId: _testLibrary.Id,
            ScheduleFile: null,
            DeliveryMode: PlayoutDeliveryMode.Loop,
            DaysToBuild: 2,
            ScreenLayoutId: null,
            CalendarMode: PlayoutCalendarMode.SempreAtivo,
            CalendarRules: new List<PlayoutCalendarRuleDto>(),
            IsEnabled: true,
            PlaybackOrder: PlayoutPlaybackOrder.Sequencial,
            WindowEndBehavior: PlayoutWindowEndBehavior.TerminarItemAtual,
            DailyStartTime: dailyStart,
            DailyEndTime: dailyEnd
        );

        Either<BaseError, CreatePlayoutResponse> createResult = await createHandler.Handle(createCmd, cts.Token);
        createResult.IsRight.ShouldBeTrue();
        int playoutId = createResult.Match(r => r.PlayoutId, _ => 0);

        Option<UniversalPlayoutViewModel> getResult = await getByIdHandler.Handle(new GetUniversalPlayoutById(playoutId), cts.Token);
        getResult.IsSome.ShouldBeTrue();
        UniversalPlayoutViewModel vm = Unwrap(getResult);

        vm.CalendarMode.ShouldBe(PlayoutCalendarMode.SempreAtivo);
        vm.DailyStartTime.ShouldBe(dailyStart);
        vm.DailyEndTime.ShouldBe(dailyEnd);
        vm.CalendarRules.ShouldBeEmpty();
    }

    [Test]
    public async Task Create_And_GetById_DiasDaSemana_WithOvernightDailyWindow_Should_Persist_And_Restore()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var createHandler = new CreateUniversalPlayoutHandler(
            _workerChannel.Writer,
            new ErsatzTV.Infrastructure.Data.Repositories.PlayoutRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ChannelRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ProgramScheduleRepository(_contextFactory));
        var getByIdHandler = new GetUniversalPlayoutByIdHandler(
            new ErsatzTV.Infrastructure.Data.Repositories.PlayoutRepository(_contextFactory));

        // Janela que cruza a meia-noite (22:00 às 02:00)
        var dailyStart = new TimeSpan(22, 0, 0);
        var dailyEnd = new TimeSpan(2, 0, 0);

        var daysRule = new PlayoutCalendarRuleDto
        {
            Index = 0,
            DaysOfWeek = CalendarDayOfWeek.Monday | CalendarDayOfWeek.Wednesday | CalendarDayOfWeek.Friday
        };

        var createCmd = new CreateUniversalPlayout(
            ChannelId: _testChannel.Id,
            SourceKind: ProgramScheduleSourceKind.Library,
            SourceId: _testLibrary.Id,
            ScheduleFile: null,
            DeliveryMode: PlayoutDeliveryMode.Loop,
            DaysToBuild: 2,
            ScreenLayoutId: null,
            CalendarMode: PlayoutCalendarMode.DiasDaSemana,
            CalendarRules: new List<PlayoutCalendarRuleDto> { daysRule },
            IsEnabled: true,
            PlaybackOrder: PlayoutPlaybackOrder.Sequencial,
            WindowEndBehavior: PlayoutWindowEndBehavior.CortarNoHorario,
            DailyStartTime: dailyStart,
            DailyEndTime: dailyEnd
        );

        Either<BaseError, CreatePlayoutResponse> createResult = await createHandler.Handle(createCmd, cts.Token);
        createResult.IsRight.ShouldBeTrue();
        int playoutId = createResult.Match(r => r.PlayoutId, _ => 0);

        Option<UniversalPlayoutViewModel> getResult = await getByIdHandler.Handle(new GetUniversalPlayoutById(playoutId), cts.Token);
        getResult.IsSome.ShouldBeTrue();
        UniversalPlayoutViewModel vm = Unwrap(getResult);

        vm.CalendarMode.ShouldBe(PlayoutCalendarMode.DiasDaSemana);
        vm.DailyStartTime.ShouldBe(dailyStart);
        vm.DailyEndTime.ShouldBe(dailyEnd);
        vm.WindowEndBehavior.ShouldBe(PlayoutWindowEndBehavior.CortarNoHorario);
        vm.CalendarRules.Count.ShouldBe(1);
        vm.CalendarRules[0].DaysOfWeek.ShouldBe(CalendarDayOfWeek.Monday | CalendarDayOfWeek.Wednesday | CalendarDayOfWeek.Friday);
    }

    [Test]
    public async Task Create_And_GetById_DatasEspecificas_WithYear_Should_Persist_And_Restore()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var createHandler = new CreateUniversalPlayoutHandler(
            _workerChannel.Writer,
            new ErsatzTV.Infrastructure.Data.Repositories.PlayoutRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ChannelRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ProgramScheduleRepository(_contextFactory));
        var getByIdHandler = new GetUniversalPlayoutByIdHandler(
            new ErsatzTV.Infrastructure.Data.Repositories.PlayoutRepository(_contextFactory));

        var startDate = new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);
        var endDate = new DateTimeOffset(2026, 12, 25, 0, 0, 0, TimeSpan.Zero);
        var dailyStart = new TimeSpan(8, 0, 0);
        var dailyEnd = new TimeSpan(12, 0, 0);

        var dateRule = new PlayoutCalendarRuleDto
        {
            Index = 0,
            DaysOfWeek = CalendarDayOfWeek.All,
            StartDate = startDate,
            EndDate = endDate,
            RecurringStartMonth = null,
            RecurringStartDay = null,
            RecurringEndMonth = null,
            RecurringEndDay = null
        };

        var createCmd = new CreateUniversalPlayout(
            ChannelId: _testChannel.Id,
            SourceKind: ProgramScheduleSourceKind.Library,
            SourceId: _testLibrary.Id,
            ScheduleFile: null,
            DeliveryMode: PlayoutDeliveryMode.Loop,
            DaysToBuild: 2,
            ScreenLayoutId: null,
            CalendarMode: PlayoutCalendarMode.DatasEspecificas,
            CalendarRules: new List<PlayoutCalendarRuleDto> { dateRule },
            IsEnabled: true,
            PlaybackOrder: PlayoutPlaybackOrder.Sequencial,
            WindowEndBehavior: PlayoutWindowEndBehavior.TerminarItemAtual,
            DailyStartTime: dailyStart,
            DailyEndTime: dailyEnd
        );

        Either<BaseError, CreatePlayoutResponse> createResult = await createHandler.Handle(createCmd, cts.Token);
        createResult.IsRight.ShouldBeTrue();
        int playoutId = createResult.Match(r => r.PlayoutId, _ => 0);

        Option<UniversalPlayoutViewModel> getResult = await getByIdHandler.Handle(new GetUniversalPlayoutById(playoutId), cts.Token);
        getResult.IsSome.ShouldBeTrue();
        UniversalPlayoutViewModel vm = Unwrap(getResult);

        vm.CalendarMode.ShouldBe(PlayoutCalendarMode.DatasEspecificas);
        vm.DailyStartTime.ShouldBe(dailyStart);
        vm.DailyEndTime.ShouldBe(dailyEnd);
        vm.CalendarRules.Count.ShouldBe(1);
        vm.CalendarRules[0].StartDate.ShouldBe(startDate);
        vm.CalendarRules[0].EndDate.ShouldBe(endDate);
        vm.CalendarRules[0].RecurringStartMonth.ShouldBeNull();
        vm.CalendarRules[0].RecurringStartDay.ShouldBeNull();
    }

    [Test]
    public async Task Create_And_GetById_DatasEspecificas_RecurringEveryYear_Should_Persist_And_Restore()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var createHandler = new CreateUniversalPlayoutHandler(
            _workerChannel.Writer,
            new ErsatzTV.Infrastructure.Data.Repositories.PlayoutRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ChannelRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ProgramScheduleRepository(_contextFactory));
        var getByIdHandler = new GetUniversalPlayoutByIdHandler(
            new ErsatzTV.Infrastructure.Data.Repositories.PlayoutRepository(_contextFactory));

        var recurringRule = new PlayoutCalendarRuleDto
        {
            Index = 0,
            DaysOfWeek = CalendarDayOfWeek.All,
            StartDate = null,
            EndDate = null,
            RecurringStartMonth = 12,
            RecurringStartDay = 24,
            RecurringEndMonth = 12,
            RecurringEndDay = 26
        };

        var createCmd = new CreateUniversalPlayout(
            ChannelId: _testChannel.Id,
            SourceKind: ProgramScheduleSourceKind.Library,
            SourceId: _testLibrary.Id,
            ScheduleFile: null,
            DeliveryMode: PlayoutDeliveryMode.Loop,
            DaysToBuild: 2,
            ScreenLayoutId: null,
            CalendarMode: PlayoutCalendarMode.DatasEspecificas,
            CalendarRules: new List<PlayoutCalendarRuleDto> { recurringRule },
            IsEnabled: true,
            PlaybackOrder: PlayoutPlaybackOrder.Sequencial,
            WindowEndBehavior: PlayoutWindowEndBehavior.TerminarItemAtual
        );

        Either<BaseError, CreatePlayoutResponse> createResult = await createHandler.Handle(createCmd, cts.Token);
        createResult.IsRight.ShouldBeTrue();
        int playoutId = createResult.Match(r => r.PlayoutId, _ => 0);

        Option<UniversalPlayoutViewModel> getResult = await getByIdHandler.Handle(new GetUniversalPlayoutById(playoutId), cts.Token);
        getResult.IsSome.ShouldBeTrue();
        UniversalPlayoutViewModel vm = Unwrap(getResult);

        vm.CalendarMode.ShouldBe(PlayoutCalendarMode.DatasEspecificas);
        vm.CalendarRules.Count.ShouldBe(1);
        vm.CalendarRules[0].StartDate.ShouldBeNull();
        vm.CalendarRules[0].EndDate.ShouldBeNull();
        vm.CalendarRules[0].RecurringStartMonth.ShouldBe(12);
        vm.CalendarRules[0].RecurringStartDay.ShouldBe(24);
        vm.CalendarRules[0].RecurringEndMonth.ShouldBe(12);
        vm.CalendarRules[0].RecurringEndDay.ShouldBe(26);
    }

    [Test]
    public async Task Update_Should_Switch_Between_CalendarModes_And_Maintain_Values()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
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
        var getByIdHandler = new GetUniversalPlayoutByIdHandler(
            new ErsatzTV.Infrastructure.Data.Repositories.PlayoutRepository(_contextFactory));

        // 1. Cria com Datas Específicas Com Ano
        var dateRule = new PlayoutCalendarRuleDto
        {
            Index = 0,
            DaysOfWeek = CalendarDayOfWeek.All,
            StartDate = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero),
            EndDate = new DateTimeOffset(2026, 6, 30, 0, 0, 0, TimeSpan.Zero)
        };

        var createCmd = new CreateUniversalPlayout(
            ChannelId: _testChannel.Id,
            SourceKind: ProgramScheduleSourceKind.Library,
            SourceId: _testLibrary.Id,
            ScheduleFile: null,
            DeliveryMode: PlayoutDeliveryMode.Loop,
            DaysToBuild: 2,
            ScreenLayoutId: null,
            CalendarMode: PlayoutCalendarMode.DatasEspecificas,
            CalendarRules: new List<PlayoutCalendarRuleDto> { dateRule },
            IsEnabled: true,
            PlaybackOrder: PlayoutPlaybackOrder.Sequencial,
            WindowEndBehavior: PlayoutWindowEndBehavior.TerminarItemAtual,
            DailyStartTime: new TimeSpan(9, 0, 0),
            DailyEndTime: new TimeSpan(17, 0, 0)
        );

        Either<BaseError, CreatePlayoutResponse> createResult = await createHandler.Handle(createCmd, cts.Token);
        createResult.IsRight.ShouldBeTrue();
        int playoutId = createResult.Match(r => r.PlayoutId, _ => 0);

        // 2. Atualiza para Datas Específicas Todo Ano com janela que cruza a meia-noite
        var recurringRule = new PlayoutCalendarRuleDto
        {
            Index = 0,
            DaysOfWeek = CalendarDayOfWeek.All,
            RecurringStartMonth = 12,
            RecurringStartDay = 20,
            RecurringEndMonth = 1,
            RecurringEndDay = 5
        };
        var newDailyStart = new TimeSpan(23, 0, 0);
        var newDailyEnd = new TimeSpan(3, 0, 0);

        var updateCmd = new UpdateUniversalPlayout(
            PlayoutId: playoutId,
            SourceKind: ProgramScheduleSourceKind.Library,
            SourceId: _testLibrary.Id,
            ScheduleFile: null,
            DeliveryMode: PlayoutDeliveryMode.Loop,
            DaysToBuild: 3,
            ScreenLayoutId: null,
            CalendarMode: PlayoutCalendarMode.DatasEspecificas,
            CalendarRules: new List<PlayoutCalendarRuleDto> { recurringRule },
            IsEnabled: true,
            PlaybackOrder: PlayoutPlaybackOrder.Aleatorio,
            WindowEndBehavior: PlayoutWindowEndBehavior.CortarNoHorario,
            DailyStartTime: newDailyStart,
            DailyEndTime: newDailyEnd
        );

        Either<BaseError, Unit> updateResult = await updateHandler.Handle(updateCmd, cts.Token);
        updateResult.IsRight.ShouldBeTrue();

        // 3. Recupera e confere paridade total
        Option<UniversalPlayoutViewModel> getResult = await getByIdHandler.Handle(new GetUniversalPlayoutById(playoutId), cts.Token);
        getResult.IsSome.ShouldBeTrue();
        UniversalPlayoutViewModel vm = Unwrap(getResult);

        vm.CalendarMode.ShouldBe(PlayoutCalendarMode.DatasEspecificas);
        vm.DailyStartTime.ShouldBe(newDailyStart);
        vm.DailyEndTime.ShouldBe(newDailyEnd);
        vm.WindowEndBehavior.ShouldBe(PlayoutWindowEndBehavior.CortarNoHorario);
        vm.CalendarRules.Count.ShouldBe(1);
        vm.CalendarRules[0].StartDate.ShouldBeNull();
        vm.CalendarRules[0].EndDate.ShouldBeNull();
        vm.CalendarRules[0].RecurringStartMonth.ShouldBe(12);
        vm.CalendarRules[0].RecurringStartDay.ShouldBe(20);
        vm.CalendarRules[0].RecurringEndMonth.ShouldBe(1);
        vm.CalendarRules[0].RecurringEndDay.ShouldBe(5);
    }

    [Test]
    public async Task Create_ScheduleSource_Should_Ignore_Or_Clear_DailyWindow()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var createHandler = new CreateUniversalPlayoutHandler(
            _workerChannel.Writer,
            new ErsatzTV.Infrastructure.Data.Repositories.PlayoutRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ChannelRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ProgramScheduleRepository(_contextFactory));
        var getByIdHandler = new GetUniversalPlayoutByIdHandler(
            new ErsatzTV.Infrastructure.Data.Repositories.PlayoutRepository(_contextFactory));

        var createCmd = new CreateUniversalPlayout(
            ChannelId: _testChannel.Id,
            SourceKind: ProgramScheduleSourceKind.Schedule,
            SourceId: _testSchedule.Id,
            ScheduleFile: null,
            DeliveryMode: PlayoutDeliveryMode.Loop,
            DaysToBuild: 2,
            ScreenLayoutId: null,
            CalendarMode: PlayoutCalendarMode.SempreAtivo,
            CalendarRules: new List<PlayoutCalendarRuleDto>(),
            IsEnabled: true,
            PlaybackOrder: PlayoutPlaybackOrder.Sequencial,
            WindowEndBehavior: PlayoutWindowEndBehavior.TerminarItemAtual,
            DailyStartTime: new TimeSpan(10, 0, 0),
            DailyEndTime: new TimeSpan(12, 0, 0)
        );

        Either<BaseError, CreatePlayoutResponse> createResult = await createHandler.Handle(createCmd, cts.Token);
        createResult.IsRight.ShouldBeTrue();
        int playoutId = createResult.Match(r => r.PlayoutId, _ => 0);

        Option<UniversalPlayoutViewModel> getResult = await getByIdHandler.Handle(new GetUniversalPlayoutById(playoutId), cts.Token);
        getResult.IsSome.ShouldBeTrue();
        UniversalPlayoutViewModel vm = Unwrap(getResult);

        // Schedule não possui janela diária (é regido pela grade)
        vm.DailyStartTime.ShouldBeNull();
        vm.DailyEndTime.ShouldBeNull();
    }

    [Test]
    public async Task Collision_Duplicate_SempreAtivo_OnSameChannel_Should_Return_CollisionError_WithConflictingName()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var createHandler = new CreateUniversalPlayoutHandler(
            _workerChannel.Writer,
            new ErsatzTV.Infrastructure.Data.Repositories.PlayoutRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ChannelRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ProgramScheduleRepository(_contextFactory));

        // 1. Cria primeiro Playout Sempre Ativo (24/7) no canal
        var firstCmd = new CreateUniversalPlayout(
            ChannelId: _testChannel.Id,
            SourceKind: ProgramScheduleSourceKind.Library,
            SourceId: _testLibrary.Id,
            ScheduleFile: null,
            DeliveryMode: PlayoutDeliveryMode.Loop,
            DaysToBuild: 2,
            ScreenLayoutId: null,
            CalendarMode: PlayoutCalendarMode.SempreAtivo,
            CalendarRules: new List<PlayoutCalendarRuleDto>(),
            IsEnabled: true,
            PlaybackOrder: PlayoutPlaybackOrder.Sequencial,
            WindowEndBehavior: PlayoutWindowEndBehavior.TerminarItemAtual,
            DailyStartTime: null,
            DailyEndTime: null
        );

        Either<BaseError, CreatePlayoutResponse> firstResult = await createHandler.Handle(firstCmd, cts.Token);
        firstResult.IsRight.ShouldBeTrue();

        // 2. Tenta criar segundo Playout Sempre Ativo (24/7) no mesmo canal
        var duplicateCmd = new CreateUniversalPlayout(
            ChannelId: _testChannel.Id,
            SourceKind: ProgramScheduleSourceKind.Library,
            SourceId: _testLibrary.Id,
            ScheduleFile: null,
            DeliveryMode: PlayoutDeliveryMode.Loop,
            DaysToBuild: 2,
            ScreenLayoutId: null,
            CalendarMode: PlayoutCalendarMode.SempreAtivo,
            CalendarRules: new List<PlayoutCalendarRuleDto>(),
            IsEnabled: true,
            PlaybackOrder: PlayoutPlaybackOrder.Sequencial,
            WindowEndBehavior: PlayoutWindowEndBehavior.TerminarItemAtual,
            DailyStartTime: null,
            DailyEndTime: null
        );

        Either<BaseError, CreatePlayoutResponse> duplicateResult = await createHandler.Handle(duplicateCmd, cts.Token);
        duplicateResult.IsLeft.ShouldBeTrue();

        string errorMessage = duplicateResult.LeftToSeq().Head().Value;
        errorMessage.ShouldContain("Conflito de agendamento");
        errorMessage.ShouldContain(_testChannel.Name);

        // Confirma que o segundo playout não foi adicionado ao banco
        await using TvContext dbContext = _contextFactory.CreateDbContext();
        int totalPlayouts = await dbContext.Playouts.CountAsync(cts.Token);
        totalPlayouts.ShouldBe(1);
    }

    [Test]
    public void UniversalPlayoutDialog_Resx_Should_Have_Full_Key_Parity_Including_Exhibition_Tab_Keys()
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

        // Chaves específicas da Aba Exibição
        neutralKeys.ShouldContain("AlwaysActive_Description");
        neutralKeys.ShouldContain("Title_DaysOfWeek");
        neutralKeys.ShouldContain("Help_DaysOfWeek");
        neutralKeys.ShouldContain("Button_SelectAllDays");
        neutralKeys.ShouldContain("Button_SelectWeekdays");
        neutralKeys.ShouldContain("Button_SelectWeekend");
        neutralKeys.ShouldContain("Error_SelectAtLeastOneDay");
        neutralKeys.ShouldContain("Title_DateRanges");
        neutralKeys.ShouldContain("Help_DateRanges");
        neutralKeys.ShouldContain("Button_AddDateRange");
        neutralKeys.ShouldContain("Label_EveryYear");
        neutralKeys.ShouldContain("Label_SpecificYear");
        neutralKeys.ShouldContain("Error_DefineAtLeastOneDateRule");
        neutralKeys.ShouldContain("Title_DailyTimeWindow");
        neutralKeys.ShouldContain("Help_DailyTimeWindow");
        neutralKeys.ShouldContain("Label_CrossMidnight");
        neutralKeys.ShouldContain("Help_CrossMidnight");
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
