using System;
using System.Collections.Generic;
using System.Data.Common;
using System.IO;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using System.Xml.Linq;
using ErsatzTV.Application;
using ErsatzTV.Application.Channels;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Scheduling;
using ErsatzTV.Core.Scheduling;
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
public class UniversalPlayoutModalTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private Channel<IBackgroundServiceRequest> _workerChannel;

    private Channel _testChannel;
    private ProgramSchedule _existingSchedule;
    private ProgramSchedule _newSchedule;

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
            Name = "Test 1080p Profile",
            ResolutionId = 1,
            ThreadCount = 0
        };
        await dbContext.FFmpegProfiles.AddAsync(ffmpegProfile);

        _testChannel = new Channel(Guid.NewGuid())
        {
            Id = 1,
            Number = "10.1",
            Name = "Canal Principal",
            FFmpegProfileId = 1,
            PlayoutMode = ChannelPlayoutMode.Continuous,
            Mode = ChannelMode.Television
        };
        await dbContext.Channels.AddAsync(_testChannel);

        _existingSchedule = new ProgramSchedule
        {
            Id = 10,
            Name = "Grade Principal 24h"
        };
        await dbContext.ProgramSchedules.AddAsync(_existingSchedule);

        _newSchedule = new ProgramSchedule
        {
            Id = 20,
            Name = "Grade Conflitante"
        };
        await dbContext.ProgramSchedules.AddAsync(_newSchedule);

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
    public async Task CreateUniversalPlayout_OnCollision_ShouldReturnErrorCitingConflictingPlayoutName()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        // Playout ativo 24/7 com Grade Principal 24h
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var existing = new Playout
            {
                Id = 101,
                ChannelId = _testChannel.Id,
                ProgramScheduleId = _existingSchedule.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                CalendarMode = PlayoutCalendarMode.SempreAtivo,
                IsEnabled = true
            };
            await dbContext.Playouts.AddAsync(existing, cts.Token);
            await dbContext.SaveChangesAsync(cts.Token);
        }

        var handler = new CreateUniversalPlayoutHandler(
            _workerChannel.Writer,
            new ErsatzTV.Infrastructure.Data.Repositories.PlayoutRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ChannelRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ProgramScheduleRepository(_contextFactory));

        // Tentativa de criar outro playout 24/7 no mesmo canal
        var command = new CreateUniversalPlayout(
            _testChannel.Id,
            ProgramScheduleSourceKind.Schedule,
            _newSchedule.Id,
            ScheduleFile: null,
            DeliveryMode: PlayoutDeliveryMode.Loop,
            PlaybackOrder: PlayoutPlaybackOrder.Sequencial,
            WindowEndBehavior: PlayoutWindowEndBehavior.TerminarItemAtual,
            FolderLibraryId: null,
            Folder: null,
            DailyStartTime: null,
            DailyEndTime: null,
            CompletedAt: null,
            DaysToBuild: 2,
            ScreenLayoutId: null,
            CalendarMode: PlayoutCalendarMode.SempreAtivo,
            CalendarRules: new List<PlayoutCalendarRuleDto>(),
            IsEnabled: true);

        Either<BaseError, CreatePlayoutResponse> result = await handler.Handle(command, cts.Token);

        result.IsLeft.ShouldBeTrue();
        string error = result.LeftToSeq().Head().Value;

        // Comprova que o erro de colisão cita explicitamente o nome do playout em conflito e o canal
        error.ShouldContain("Conflito de agendamento");
        error.ShouldContain("Grade Principal 24h");
        error.ShouldContain(_testChannel.Name);

        // Comprova que não persistiu o playout conflitante
        await using (TvContext verifyContext = _contextFactory.CreateDbContext())
        {
            int count = await verifyContext.Playouts.CountAsync(cts.Token);
            count.ShouldBe(1);
        }
    }

    [Test]
    public async Task UpdateUniversalPlayout_OnCollision_ShouldReturnErrorCitingConflictingPlayoutName()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        // Dois playouts: p1 ativo 24/7 ("Grade Principal 24h"), p2 inativo
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var p1 = new Playout
            {
                Id = 201,
                ChannelId = _testChannel.Id,
                ProgramScheduleId = _existingSchedule.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                CalendarMode = PlayoutCalendarMode.SempreAtivo,
                IsEnabled = true
            };
            var p2 = new Playout
            {
                Id = 202,
                ChannelId = _testChannel.Id,
                ProgramScheduleId = _newSchedule.Id,
                ScheduleKind = PlayoutScheduleKind.Classic,
                CalendarMode = PlayoutCalendarMode.SempreAtivo,
                IsEnabled = false
            };
            await dbContext.Playouts.AddRangeAsync(new[] { p1, p2 }, cts.Token);
            await dbContext.SaveChangesAsync(cts.Token);
        }

        var handler = new UpdateUniversalPlayoutHandler(
            _workerChannel.Writer,
            new ErsatzTV.Infrastructure.Data.Repositories.PlayoutRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ChannelRepository(_contextFactory),
            new ErsatzTV.Infrastructure.Data.Repositories.ProgramScheduleRepository(_contextFactory));

        // Edição do playout 202 tentando ativá-lo como Sempre Ativo (colidindo com o 201)
        var command = new UpdateUniversalPlayout(
            202,
            ProgramScheduleSourceKind.Schedule,
            _newSchedule.Id,
            ScheduleFile: null,
            DeliveryMode: PlayoutDeliveryMode.Loop,
            PlaybackOrder: PlayoutPlaybackOrder.Sequencial,
            WindowEndBehavior: PlayoutWindowEndBehavior.TerminarItemAtual,
            FolderLibraryId: null,
            Folder: null,
            DailyStartTime: null,
            DailyEndTime: null,
            CompletedAt: null,
            DaysToBuild: 2,
            ScreenLayoutId: null,
            CalendarMode: PlayoutCalendarMode.SempreAtivo,
            CalendarRules: new List<PlayoutCalendarRuleDto>(),
            IsEnabled: true);

        Either<BaseError, Unit> result = await handler.Handle(command, cts.Token);

        result.IsLeft.ShouldBeTrue();
        string error = result.LeftToSeq().Head().Value;

        // Comprova que o erro de colisão na edição cita explicitamente o nome do playout conflitante
        error.ShouldContain("Conflito de agendamento");
        error.ShouldContain("Grade Principal 24h");

        // Comprova que p2 permaneceu desativado no banco
        await using (TvContext verifyContext = _contextFactory.CreateDbContext())
        {
            Playout? p2InDb = await verifyContext.Playouts.FindAsync(new object[] { 202 }, cts.Token);
            p2InDb.ShouldNotBeNull();
            p2InDb.IsEnabled.ShouldBeFalse();
        }
    }

    [Test]
    public void UniversalPlayoutDialog_Resx_ShouldContain_RequiredModalTitlesAndTabKeys()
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

        Dictionary<string, string> neutralDict = neutralDoc.Root!.Elements("data")
            .ToDictionary(e => e.Attribute("name")!.Value, e => e.Element("value")!.Value);
        Dictionary<string, string> ptBrDict = ptBrDoc.Root!.Elements("data")
            .ToDictionary(e => e.Attribute("name")!.Value, e => e.Element("value")!.Value);

        // Título simplificado Novo Playout / Editar Playout
        ptBrDict["Title_CreatePlayout"].ShouldBe("Novo Playout");
        ptBrDict["Title_EditPlayout"].ShouldBe("Editar Playout");
        neutralDict["Title_CreatePlayout"].ShouldBe("New Playout");
        neutralDict["Title_EditPlayout"].ShouldBe("Edit Playout");

        // 3 Abas: Origem, Reprodução, Exibição
        ptBrDict["Tab_Source"].ShouldBe("Origem");
        ptBrDict["Tab_Playback"].ShouldBe("Reprodução");
        ptBrDict["Tab_Exhibition"].ShouldBe("Exibição");
        neutralDict["Tab_Source"].ShouldBe("Source");
        neutralDict["Tab_Playback"].ShouldBe("Playback");
        neutralDict["Tab_Exhibition"].ShouldBe("Exhibition");

        // Topo fixo: Ativar Playout e Busca de canais
        ptBrDict["Label_PlayoutEnabled"].ShouldBe("Ativar Playout");
        ptBrDict.ContainsKey("Search_Channel").ShouldBeTrue();
        ptBrDict.ContainsKey("Empty_NoChannelsFound").ShouldBeTrue();

        neutralDict.ContainsKey("Search_Channel").ShouldBeTrue();
        neutralDict.ContainsKey("Empty_NoChannelsFound").ShouldBeTrue();
    }

    [Test]
    public void UniversalPlayoutDialog_Razor_ShouldNotContain_HtmlComments_BeforeElseBlocks()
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

        string razorPath = Path.Combine(ersatzTvDir, "Shared", "UniversalPlayoutDialog.razor");
        File.Exists(razorPath).ShouldBeTrue();

        string razorContent = File.ReadAllText(razorPath);

        // Regex para capturar comentários HTML antes de else ou else if
        var regex = new System.Text.RegularExpressions.Regex(@"(?s)<!--.*?-->\s*else");
        System.Text.RegularExpressions.MatchCollection matches = regex.Matches(razorContent);

        matches.Count.ShouldBe(
            0,
            $"Encontrado(s) {matches.Count} comentário(s) HTML imediatamente antes de cláusulas 'else'/'else if' em UniversalPlayoutDialog.razor, o que quebra o parser Razor e vaza código na tela como texto puro.");

        // Também garantir que não existam tags HTML entre } e else
        var markupBeforeElseRegex = new System.Text.RegularExpressions.Regex(@"(?s)\}\s*<[^>]+>\s*else");
        System.Text.RegularExpressions.MatchCollection markupMatches = markupBeforeElseRegex.Matches(razorContent);

        markupMatches.Count.ShouldBe(
            0,
            $"Encontrada marcação HTML entre '}}' e 'else' em UniversalPlayoutDialog.razor.");
    }

    [Test]
    public void AllRazorFiles_ShouldNotContain_HtmlComments_OrMarkup_BeforeElseBlocks()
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

        string[] razorFiles = Directory.GetFiles(ersatzTvDir, "*.razor", SearchOption.AllDirectories);
        razorFiles.Length.ShouldBeGreaterThan(0);

        var commentBeforeElseRegex = new System.Text.RegularExpressions.Regex(@"(?s)<!--.*?-->\s*else");
        var markupBeforeElseRegex = new System.Text.RegularExpressions.Regex(@"(?s)\}\s*<[^>]+>\s*else");

        foreach (string file in razorFiles)
        {
            string content = File.ReadAllText(file);
            commentBeforeElseRegex.IsMatch(content).ShouldBeFalse(
                $"Comentário HTML encontrado antes de cláusula else no arquivo: {Path.GetFileName(file)}");
            markupBeforeElseRegex.IsMatch(content).ShouldBeFalse(
                $"Marcação HTML encontrada entre '}}' e 'else' no arquivo: {Path.GetFileName(file)}");
        }
    }

    [Test]
    public void RazorFiles_ShouldNotContain_LeakedCSharpElseIfMarkup()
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

        string[] razorFiles = Directory.GetFiles(ersatzTvDir, "*.razor", SearchOption.AllDirectories);
        foreach (string file in razorFiles)
        {
            string content = File.ReadAllText(file);
            // Verifica que em nenhum arquivo razor há a expressão de sourceKind vazando fora de @code
            int codeIndex = content.IndexOf("@code", StringComparison.Ordinal);
            string markupSection = codeIndex >= 0 ? content.Substring(0, codeIndex) : content;

            markupSection.Contains("else if (_sourceKind == ProgramScheduleSourceKind.Playlist)")
                .ShouldBeFalse($"Texto C# vazando como marcação no arquivo: {Path.GetFileName(file)}");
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
