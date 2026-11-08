using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Application.ScreenLayouts;
using ErsatzTV.Application.ScreenLayouts.Commands;
using ErsatzTV.Application.ScreenLayouts.Queries;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Streaming;
using ErsatzTV.Infrastructure;
using ErsatzTV.Infrastructure.Data;
using LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Tests.ScreenLayouts;

[TestFixture]
public class ScreenLayoutHandlerTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private ICustomPageRenderer _customPageRenderer;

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

        _customPageRenderer = Substitute.For<ICustomPageRenderer>();
    }

    [TearDown]
    public async Task TearDown()
    {
        await _connection.DisposeAsync();
    }

    [Test]
    public async Task Create_ScreenLayout_With_Elements_And_Rules_Should_Persist()
    {
        var elements = new List<ScreenLayoutElementDto>
        {
            new()
            {
                Id = 1,
                Name = "Logo Canal",
                ElementType = ScreenLayoutElementType.Image,
                X = 0.85,
                Y = 0.05,
                Width = 0.10,
                Height = 0.08,
                Opacity = 0.9,
                ContentPath = "/media/logo.png"
            },
            new()
            {
                Id = 2,
                Name = "Relógio",
                ElementType = ScreenLayoutElementType.Text,
                X = 0.05,
                Y = 0.90,
                Width = 0.20,
                Height = 0.05,
                Opacity = 1.0,
                TextContent = "%H:%M:%S"
            }
        };

        var rules = new List<ScreenLayoutRuleDto>
        {
            new()
            {
                ElementId = 1,
                Trigger = ScreenLayoutRuleTrigger.ProgramStart,
                Action = ScreenLayoutRuleAction.Show,
                OffsetSeconds = 5,
                DurationSeconds = 15
            }
        };

        var command = new SaveScreenLayout(0, "Layout Principal", "16:9", elements, rules);
        var handler = new SaveScreenLayoutHandler(_contextFactory, _customPageRenderer);

        Either<Core.BaseError, int> result = await handler.Handle(command, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        int layoutId = result.RightToSeq().Head();
        layoutId.ShouldBeGreaterThan(0);

        await using TvContext dbContext = _contextFactory.CreateDbContext();
        ScreenLayout? saved = await dbContext.ScreenLayouts
            .Include(l => l.Elements)
            .Include(l => l.Rules)
            .FirstOrDefaultAsync(l => l.Id == layoutId);

        saved.ShouldNotBeNull();
        saved.Name.ShouldBe("Layout Principal");
        saved.AspectRatio.ShouldBe("16:9");
        saved.Elements.Count.ShouldBe(2);
        saved.Rules.Count.ShouldBe(1);

        ScreenLayoutElement? imageEl = saved.Elements.FirstOrDefault(e => e.Name == "Logo Canal");
        imageEl.ShouldNotBeNull();
        imageEl.ElementType.ShouldBe(ScreenLayoutElementType.Image);
        imageEl.ContentPath.ShouldBe("/media/logo.png");
        imageEl.Opacity.ShouldBe(0.9);

        ScreenLayoutRule? rule = saved.Rules.FirstOrDefault();
        rule.ShouldNotBeNull();
        rule.Trigger.ShouldBe(ScreenLayoutRuleTrigger.ProgramStart);
        rule.Action.ShouldBe(ScreenLayoutRuleAction.Show);
        rule.OffsetSeconds.ShouldBe(5);
        rule.DurationSeconds.ShouldBe(15);
    }

    [Test]
    public async Task Create_ScreenLayout_With_CustomPage_Should_Enqueue_Render()
    {
        var elements = new List<ScreenLayoutElementDto>
        {
            new()
            {
                Name = "Widget Clima",
                ElementType = ScreenLayoutElementType.CustomPage,
                X = 0.1,
                Y = 0.1,
                Width = 0.3,
                Height = 0.3,
                HtmlContent = "<div>Clima</div>",
                CssContent = "div { color: red; }",
                AnimationDurationSeconds = 10,
                AnimationFps = 60
            }
        };

        var command = new SaveScreenLayout(0, "Layout com HTML", "16:9", elements);
        var handler = new SaveScreenLayoutHandler(_contextFactory, _customPageRenderer);

        Either<Core.BaseError, int> result = await handler.Handle(command, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        _customPageRenderer.Received(1).EnqueueRender(Arg.Is<CustomPageRenderRequest>(r =>
            r.HtmlContent == "<div>Clima</div>" &&
            r.CssContent == "div { color: red; }" &&
            r.AnimationDurationSeconds == 10 &&
            r.AnimationFps == 60));
    }

    [Test]
    public async Task Create_ScreenLayout_With_Empty_Name_Should_Return_Error()
    {
        var command = new SaveScreenLayout(0, "   ");
        var handler = new SaveScreenLayoutHandler(_contextFactory, _customPageRenderer);

        Either<Core.BaseError, int> result = await handler.Handle(command, CancellationToken.None);

        result.IsLeft.ShouldBeTrue();
    }

    [Test]
    public async Task GetScreenLayouts_Should_Return_All_Layouts()
    {
        var saveHandler = new SaveScreenLayoutHandler(_contextFactory);
        await saveHandler.Handle(new SaveScreenLayout(0, "Layout B", "16:9"), CancellationToken.None);
        await saveHandler.Handle(new SaveScreenLayout(0, "Layout A", "4:3"), CancellationToken.None);

        var queryHandler = new GetScreenLayoutsHandler(_contextFactory);
        List<ScreenLayoutViewModel> layouts = await queryHandler.Handle(new GetScreenLayouts(), CancellationToken.None);

        layouts.Count.ShouldBe(2);
        layouts[0].Name.ShouldBe("Layout A");
        layouts[0].AspectRatio.ShouldBe("4:3");
        layouts[1].Name.ShouldBe("Layout B");
        layouts[1].AspectRatio.ShouldBe("16:9");
    }

    [Test]
    public async Task GetScreenLayoutsWithDetails_Should_Return_Full_Details()
    {
        var elements = new List<ScreenLayoutElementDto>
        {
            new()
            {
                Name = "Ticker",
                ElementType = ScreenLayoutElementType.Text,
                TextContent = "Notícias do Dia",
                X = 0,
                Y = 0.9,
                Width = 1,
                Height = 0.1
            }
        };

        var saveHandler = new SaveScreenLayoutHandler(_contextFactory);
        var saveResult = await saveHandler.Handle(new SaveScreenLayout(0, "Layout Jornal", "16:9", elements), CancellationToken.None);
        saveResult.IsRight.ShouldBeTrue();

        var queryHandler = new GetScreenLayoutsWithDetailsHandler(_contextFactory);
        List<ScreenLayoutDetailViewModel> details = await queryHandler.Handle(new GetScreenLayoutsWithDetails(), CancellationToken.None);

        details.Count.ShouldBe(1);
        details[0].Name.ShouldBe("Layout Jornal");
        details[0].Elements.Count.ShouldBe(1);
        details[0].Elements[0].Name.ShouldBe("Ticker");
        details[0].Elements[0].TextContent.ShouldBe("Notícias do Dia");
    }

    [Test]
    public async Task GetScreenLayoutById_Should_Return_Layout_When_Exists()
    {
        var elements = new List<ScreenLayoutElementDto>
        {
            new()
            {
                Name = "Overlay",
                ElementType = ScreenLayoutElementType.Image,
                ContentPath = "/assets/overlay.png"
            }
        };

        var saveHandler = new SaveScreenLayoutHandler(_contextFactory);
        var saveResult = await saveHandler.Handle(new SaveScreenLayout(0, "Layout Especial", "4:3", elements), CancellationToken.None);
        int layoutId = saveResult.RightToSeq().Head();

        var queryHandler = new GetScreenLayoutByIdHandler(_contextFactory);
        Option<ScreenLayoutDetailViewModel> queryResult = await queryHandler.Handle(new GetScreenLayoutById(layoutId), CancellationToken.None);

        queryResult.IsSome.ShouldBeTrue();
        ScreenLayoutDetailViewModel detail = queryResult.Match(v => v, () => throw new Exception("Expected some"));
        detail.Id.ShouldBe(layoutId);
        detail.Name.ShouldBe("Layout Especial");
        detail.AspectRatio.ShouldBe("4:3");
        detail.Elements.Count.ShouldBe(1);
        detail.Elements[0].Name.ShouldBe("Overlay");
        detail.Elements[0].ContentPath.ShouldBe("/assets/overlay.png");
    }

    [Test]
    public async Task GetScreenLayoutById_Should_Return_None_When_NotFound()
    {
        var queryHandler = new GetScreenLayoutByIdHandler(_contextFactory);
        Option<ScreenLayoutDetailViewModel> queryResult = await queryHandler.Handle(new GetScreenLayoutById(9999), CancellationToken.None);

        queryResult.IsNone.ShouldBeTrue();
    }

    [Test]
    public async Task Update_ScreenLayout_Should_Update_Name_AspectRatio_And_Elements()
    {
        var initialElements = new List<ScreenLayoutElementDto>
        {
            new() { Name = "Elemento Antigo", ElementType = ScreenLayoutElementType.Text, TextContent = "Antigo" }
        };

        var saveHandler = new SaveScreenLayoutHandler(_contextFactory);
        var saveResult = await saveHandler.Handle(new SaveScreenLayout(0, "Layout Inicial", "16:9", initialElements), CancellationToken.None);
        int layoutId = saveResult.RightToSeq().Head();

        var updatedElements = new List<ScreenLayoutElementDto>
        {
            new() { Name = "Elemento Novo 1", ElementType = ScreenLayoutElementType.Image, ContentPath = "/novo1.png" },
            new() { Name = "Elemento Novo 2", ElementType = ScreenLayoutElementType.Video, ContentPath = "/novo2.mp4" }
        };

        var updateCommand = new SaveScreenLayout(layoutId, "Layout Atualizado", "4:3", updatedElements);
        var updateResult = await saveHandler.Handle(updateCommand, CancellationToken.None);

        updateResult.IsRight.ShouldBeTrue();
        updateResult.RightToSeq().Head().ShouldBe(layoutId);

        var queryHandler = new GetScreenLayoutByIdHandler(_contextFactory);
        Option<ScreenLayoutDetailViewModel> queryResult = await queryHandler.Handle(new GetScreenLayoutById(layoutId), CancellationToken.None);

        queryResult.IsSome.ShouldBeTrue();
        ScreenLayoutDetailViewModel detail = queryResult.Match(v => v, () => throw new Exception("Expected some"));
        detail.Name.ShouldBe("Layout Atualizado");
        detail.AspectRatio.ShouldBe("4:3");
        detail.Elements.Count.ShouldBe(2);
        detail.Elements.Any(e => e.Name == "Elemento Antigo").ShouldBeFalse();
        detail.Elements.Any(e => e.Name == "Elemento Novo 1").ShouldBeTrue();
        detail.Elements.Any(e => e.Name == "Elemento Novo 2").ShouldBeTrue();
    }

    [Test]
    public async Task AspectRatio_Save_And_Update_Should_Persist_Correctly()
    {
        var saveHandler = new SaveScreenLayoutHandler(_contextFactory);
        var getByIdHandler = new GetScreenLayoutByIdHandler(_contextFactory);

        // 1. Salvar layout com AspectRatio = "4:3"
        var saveResult = await saveHandler.Handle(
            new SaveScreenLayout(0, "Layout Retro", "4:3"),
            CancellationToken.None);

        saveResult.IsRight.ShouldBeTrue();
        int layoutId = saveResult.RightToSeq().Head();
        layoutId.ShouldBeGreaterThan(0);

        // 2. Consultar via GetScreenLayoutById e confirmar que o valor retornado é "4:3"
        Option<ScreenLayoutDetailViewModel> queryResult1 = await getByIdHandler.Handle(
            new GetScreenLayoutById(layoutId),
            CancellationToken.None);

        queryResult1.IsSome.ShouldBeTrue();
        ScreenLayoutDetailViewModel detail1 = queryResult1.Match(v => v, () => throw new Exception("Expected some"));
        detail1.AspectRatio.ShouldBe("4:3");

        // 3. Atualizar para "16:9"
        var updateResult = await saveHandler.Handle(
            new SaveScreenLayout(layoutId, "Layout Retro", "16:9"),
            CancellationToken.None);

        updateResult.IsRight.ShouldBeTrue();
        updateResult.RightToSeq().Head().ShouldBe(layoutId);

        // 4. Consultar novamente e confirmar "16:9"
        Option<ScreenLayoutDetailViewModel> queryResult2 = await getByIdHandler.Handle(
            new GetScreenLayoutById(layoutId),
            CancellationToken.None);

        queryResult2.IsSome.ShouldBeTrue();
        ScreenLayoutDetailViewModel detail2 = queryResult2.Match(v => v, () => throw new Exception("Expected some"));
        detail2.AspectRatio.ShouldBe("16:9");
    }

    [Test]
    public async Task Delete_ScreenLayout_Should_Cascade_Delete_Elements_And_Rules()
    {
        var elements = new List<ScreenLayoutElementDto>
        {
            new() { Id = 1, Name = "Elemento 1", ElementType = ScreenLayoutElementType.Text, TextContent = "Texto" },
            new() { Id = 2, Name = "Elemento 2", ElementType = ScreenLayoutElementType.Image, ContentPath = "/img.png" }
        };

        var rules = new List<ScreenLayoutRuleDto>
        {
            new()
            {
                ElementId = 1,
                Trigger = ScreenLayoutRuleTrigger.Always,
                Action = ScreenLayoutRuleAction.Show
            }
        };

        var saveHandler = new SaveScreenLayoutHandler(_contextFactory);
        var saveResult = await saveHandler.Handle(new SaveScreenLayout(0, "Para Deletar", "16:9", elements, rules), CancellationToken.None);
        int layoutId = saveResult.RightToSeq().Head();

        var deleteHandler = new DeleteScreenLayoutHandler(_contextFactory);
        var deleteResult = await deleteHandler.Handle(new DeleteScreenLayout(layoutId), CancellationToken.None);

        deleteResult.IsRight.ShouldBeTrue();

        await using TvContext dbContext = _contextFactory.CreateDbContext();
        ScreenLayout? layoutInDb = await dbContext.ScreenLayouts.FirstOrDefaultAsync(l => l.Id == layoutId);
        layoutInDb.ShouldBeNull();

        List<ScreenLayoutElement> elementsInDb = await dbContext.ScreenLayoutElements
            .Where(e => e.ScreenLayoutId == layoutId)
            .ToListAsync();
        elementsInDb.Count.ShouldBe(0);

        List<ScreenLayoutRule> rulesInDb = await dbContext.ScreenLayoutRules
            .Where(r => r.ScreenLayoutId == layoutId)
            .ToListAsync();
        rulesInDb.Count.ShouldBe(0);
    }

    [Test]
    public async Task Duplicate_ScreenLayout_Should_Create_Independent_Copy()
    {
        var elements = new List<ScreenLayoutElementDto>
        {
            new()
            {
                Id = 1,
                Name = "Logo Topo",
                ElementType = ScreenLayoutElementType.Image,
                ContentPath = "/media/logo.png",
                X = 0.8,
                Y = 0.05,
                Width = 0.15,
                Height = 0.1,
                Opacity = 0.9,
                ZIndex = 1
            },
            new()
            {
                Id = 2,
                Name = "GC Notícias",
                ElementType = ScreenLayoutElementType.Text,
                TextContent = "Plantão HMCast",
                X = 0.05,
                Y = 0.85,
                Width = 0.5,
                Height = 0.08,
                Opacity = 1.0,
                ZIndex = 2
            }
        };

        var rules = new List<ScreenLayoutRuleDto>
        {
            new()
            {
                ElementId = 1,
                Trigger = ScreenLayoutRuleTrigger.ProgramStart,
                Action = ScreenLayoutRuleAction.Show,
                OffsetSeconds = 0,
                DurationSeconds = 30
            }
        };

        var saveHandler = new SaveScreenLayoutHandler(_contextFactory);
        var originalResult = await saveHandler.Handle(
            new SaveScreenLayout(0, "Layout Original", "16:9", elements, rules),
            CancellationToken.None);
        int originalId = originalResult.RightToSeq().Head();

        var getByIdHandler = new GetScreenLayoutByIdHandler(_contextFactory);
        var originalDetailOpt = await getByIdHandler.Handle(new GetScreenLayoutById(originalId), CancellationToken.None);
        originalDetailOpt.IsSome.ShouldBeTrue();
        var originalDetail = originalDetailOpt.Match(v => v, () => throw new Exception("Expected some"));

        // Duplicação (como feito na tela de catálogo)
        var clonedElements = originalDetail.Elements.Select(e => new ScreenLayoutElementDto
        {
            Id = 0,
            Name = e.Name,
            ElementType = e.ElementType,
            ZIndex = e.ZIndex,
            X = e.X,
            Y = e.Y,
            Width = e.Width,
            Height = e.Height,
            Opacity = e.Opacity,
            ContentPath = e.ContentPath,
            TextContent = e.TextContent,
            HtmlContent = e.HtmlContent,
            CssContent = e.CssContent,
            FadeInMs = e.FadeInMs,
            FadeOutMs = e.FadeOutMs,
            AnimationDurationSeconds = e.AnimationDurationSeconds,
            AnimationFps = e.AnimationFps
        }).ToList();

        var clonedRules = originalDetail.Rules.Select(r => new ScreenLayoutRuleDto
        {
            Id = 0,
            ElementId = 0,
            Trigger = r.Trigger,
            Action = r.Action,
            OffsetSeconds = r.OffsetSeconds,
            DurationSeconds = r.DurationSeconds
        }).ToList();

        var duplicateResult = await saveHandler.Handle(
            new SaveScreenLayout(0, $"{originalDetail.Name} (Cópia)", originalDetail.AspectRatio, clonedElements, clonedRules),
            CancellationToken.None);
        duplicateResult.IsRight.ShouldBeTrue();
        int duplicateId = duplicateResult.RightToSeq().Head();

        duplicateId.ShouldNotBe(originalId);

        var duplicateDetailOpt = await getByIdHandler.Handle(new GetScreenLayoutById(duplicateId), CancellationToken.None);
        duplicateDetailOpt.IsSome.ShouldBeTrue();
        var duplicateDetail = duplicateDetailOpt.Match(v => v, () => throw new Exception("Expected some"));

        duplicateDetail.Name.ShouldBe("Layout Original (Cópia)");
        duplicateDetail.AspectRatio.ShouldBe("16:9");
        duplicateDetail.Elements.Count.ShouldBe(2);
        duplicateDetail.Rules.Count.ShouldBe(1);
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
