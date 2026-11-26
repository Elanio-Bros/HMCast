using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Application.Commercials;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Infrastructure;
using ErsatzTV.Infrastructure.Data;
using ErsatzTV.Infrastructure.Data.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Tests.Commercials;

[TestFixture]
public class CommercialPresetTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private ICommercialPresetRepository _repository;
    private int _libraryPathId;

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
        _repository = new CommercialPresetRepository(_contextFactory);

        await using TvContext dbContext = _contextFactory.CreateDbContext();
        await dbContext.Database.EnsureCreatedAsync();

        var mediaSource = new LocalMediaSource();
        var library = new LocalLibrary { MediaKind = LibraryMediaKind.OtherVideos, MediaSource = mediaSource };
        var libraryPath = new LibraryPath { Path = "/media/commercials", Library = library };
        await dbContext.LocalMediaSources.AddAsync(mediaSource);
        await dbContext.LocalLibraries.AddAsync(library);
        await dbContext.LibraryPaths.AddAsync(libraryPath);
        await dbContext.SaveChangesAsync();
        _libraryPathId = libraryPath.Id;
    }

    [TearDown]
    public async Task TearDown()
    {
        await _connection.DisposeAsync();
    }

    [Test]
    public async Task CreateCommercialPreset_With_CollectionId_Should_Succeed()
    {
        await using TvContext dbContext = _contextFactory.CreateDbContext();
        var collection = new Collection { Name = "Vinhetas de Abertura" };
        await dbContext.Collections.AddAsync(collection);
        await dbContext.SaveChangesAsync();

        var handler = new CreateCommercialPresetHandler(_repository);
        var command = new CreateCommercialPreset(
            "Vinheta Padrão",
            CommercialKind.Preroll,
            collection.Id,
            null,
            TimeSpan.FromSeconds(15),
            2,
            true,
            PlaybackOrder.Chronological);

        var result = await handler.Handle(command, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        result.IfRight(vm =>
        {
            vm.Id.ShouldBeGreaterThan(0);
            vm.Name.ShouldBe("Vinheta Padrão");
            vm.Kind.ShouldBe(CommercialKind.Preroll);
            vm.CollectionId.ShouldBe(collection.Id);
            vm.CollectionName.ShouldBe("Vinhetas de Abertura");
            vm.MediaItemId.ShouldBeNull();
            vm.TargetDuration.ShouldBe(TimeSpan.FromSeconds(15));
            vm.PadSeconds.ShouldBe(2);
            vm.StrictDuration.ShouldBeTrue();
            vm.PlaybackOrder.ShouldBe(PlaybackOrder.Chronological);
        });
    }

    [Test]
    public async Task CreateCommercialPreset_With_MediaItemId_Should_Succeed_And_Resolve_Title()
    {
        await using TvContext dbContext = _contextFactory.CreateDbContext();
        var otherVideo = new OtherVideo { LibraryPathId = _libraryPathId };
        await dbContext.OtherVideos.AddAsync(otherVideo);
        await dbContext.SaveChangesAsync();

        var metadata = new OtherVideoMetadata
        {
            OtherVideoId = otherVideo.Id,
            Title = "Comercial Institucional 2026"
        };
        await dbContext.OtherVideoMetadata.AddAsync(metadata);
        await dbContext.SaveChangesAsync();

        var handler = new CreateCommercialPresetHandler(_repository);
        var command = new CreateCommercialPreset(
            "Comercial Único",
            CommercialKind.Midroll,
            null,
            otherVideo.Id,
            TimeSpan.FromSeconds(30),
            null,
            false,
            PlaybackOrder.Random);

        var result = await handler.Handle(command, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        result.IfRight(vm =>
        {
            vm.Id.ShouldBeGreaterThan(0);
            vm.Name.ShouldBe("Comercial Único");
            vm.Kind.ShouldBe(CommercialKind.Midroll);
            vm.CollectionId.ShouldBeNull();
            vm.MediaItemId.ShouldBe(otherVideo.Id);
            vm.MediaItemTitle.ShouldBe("Comercial Institucional 2026");
            vm.TargetDuration.ShouldBe(TimeSpan.FromSeconds(30));
            vm.PadSeconds.ShouldBeNull();
            vm.StrictDuration.ShouldBeFalse();
            vm.PlaybackOrder.ShouldBe(PlaybackOrder.Random);
        });
    }

    [Test]
    public async Task CreateCommercialPreset_Validation_Should_Fail_When_Name_Is_Empty()
    {
        var handler = new CreateCommercialPresetHandler(_repository);
        var command = new CreateCommercialPreset(
            "",
            CommercialKind.Filler,
            1,
            null,
            null,
            null,
            false,
            PlaybackOrder.Random);

        var result = await handler.Handle(command, CancellationToken.None);

        result.IsLeft.ShouldBeTrue();
    }

    [Test]
    public async Task CreateCommercialPreset_Validation_Should_Fail_When_No_Source_Is_Provided()
    {
        var handler = new CreateCommercialPresetHandler(_repository);
        var command = new CreateCommercialPreset(
            "Preset Sem Fonte",
            CommercialKind.Filler,
            null,
            null,
            null,
            null,
            false,
            PlaybackOrder.Random);

        var result = await handler.Handle(command, CancellationToken.None);

        result.IsLeft.ShouldBeTrue();
    }

    [Test]
    public async Task UpdateCommercialPreset_Should_Update_Fields_And_Persist()
    {
        await using TvContext dbContext = _contextFactory.CreateDbContext();
        var collection1 = new Collection { Name = "Coleção Inicial" };
        var collection2 = new Collection { Name = "Coleção Atualizada" };
        await dbContext.Collections.AddRangeAsync(collection1, collection2);
        await dbContext.SaveChangesAsync();

        var preset = new CommercialPreset
        {
            Name = "Comercial Original",
            Kind = CommercialKind.Filler,
            CollectionId = collection1.Id,
            TargetDuration = TimeSpan.FromMinutes(1),
            PadSeconds = 10,
            StrictDuration = false,
            PlaybackOrder = PlaybackOrder.Random
        };
        await dbContext.CommercialPresets.AddAsync(preset);
        await dbContext.SaveChangesAsync();

        var updateHandler = new UpdateCommercialPresetHandler(_repository);
        var updateCommand = new UpdateCommercialPreset(
            preset.Id,
            "Comercial Modificado",
            CommercialKind.Pad,
            collection2.Id,
            null,
            TimeSpan.FromMinutes(2),
            5,
            true,
            PlaybackOrder.Shuffle);

        var result = await updateHandler.Handle(updateCommand, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        result.IfRight(vm =>
        {
            vm.Id.ShouldBe(preset.Id);
            vm.Name.ShouldBe("Comercial Modificado");
            vm.Kind.ShouldBe(CommercialKind.Pad);
            vm.CollectionId.ShouldBe(collection2.Id);
            vm.CollectionName.ShouldBe("Coleção Atualizada");
            vm.TargetDuration.ShouldBe(TimeSpan.FromMinutes(2));
            vm.PadSeconds.ShouldBe(5);
            vm.StrictDuration.ShouldBeTrue();
            vm.PlaybackOrder.ShouldBe(PlaybackOrder.Shuffle);
        });

        // Verifica persistência no banco
        await using TvContext verifyContext = _contextFactory.CreateDbContext();
        var saved = await verifyContext.CommercialPresets.FirstOrDefaultAsync(p => p.Id == preset.Id);
        saved.ShouldNotBeNull();
        saved.Name.ShouldBe("Comercial Modificado");
        saved.Kind.ShouldBe(CommercialKind.Pad);
        saved.CollectionId.ShouldBe(collection2.Id);
        saved.TargetDuration.ShouldBe(TimeSpan.FromMinutes(2));
        saved.PadSeconds.ShouldBe(5);
        saved.StrictDuration.ShouldBeTrue();
        saved.PlaybackOrder.ShouldBe(PlaybackOrder.Shuffle);
    }

    [Test]
    public async Task GetAllCommercialPresets_Should_Return_List_With_Resolved_Titles()
    {
        await using TvContext dbContext = _contextFactory.CreateDbContext();
        var collection = new Collection { Name = "Coleção Teste" };
        await dbContext.Collections.AddAsync(collection);

        var movie = new Movie { LibraryPathId = _libraryPathId };
        await dbContext.Movies.AddAsync(movie);
        await dbContext.SaveChangesAsync();

        var movieMetadata = new MovieMetadata { MovieId = movie.Id, Title = "Filme Comercial Promocional" };
        await dbContext.MovieMetadata.AddAsync(movieMetadata);

        var preset1 = new CommercialPreset
        {
            Name = "Preset 1",
            Kind = CommercialKind.Postroll,
            CollectionId = collection.Id,
            PlaybackOrder = PlaybackOrder.Random
        };
        var preset2 = new CommercialPreset
        {
            Name = "Preset 2",
            Kind = CommercialKind.Preroll,
            MediaItemId = movie.Id,
            PlaybackOrder = PlaybackOrder.Chronological
        };
        await dbContext.CommercialPresets.AddRangeAsync(preset1, preset2);
        await dbContext.SaveChangesAsync();

        var queryHandler = new GetAllCommercialPresetsHandler(_repository);
        List<CommercialPresetViewModel> presets = await queryHandler.Handle(new GetAllCommercialPresets(), CancellationToken.None);

        presets.Count.ShouldBe(2);

        var p1 = presets.FirstOrDefault(p => p.Name == "Preset 1");
        p1.ShouldNotBeNull();
        p1.CollectionName.ShouldBe("Coleção Teste");

        var p2 = presets.FirstOrDefault(p => p.Name == "Preset 2");
        p2.ShouldNotBeNull();
        p2.MediaItemTitle.ShouldBe("Filme Comercial Promocional");
    }

    [Test]
    public async Task SearchCommercialMediaItems_Should_Return_Matching_Items()
    {
        await using TvContext dbContext = _contextFactory.CreateDbContext();
        var otherVideo1 = new OtherVideo { LibraryPathId = _libraryPathId };
        var otherVideo2 = new OtherVideo { LibraryPathId = _libraryPathId };
        await dbContext.OtherVideos.AddRangeAsync(otherVideo1, otherVideo2);
        await dbContext.SaveChangesAsync();

        await dbContext.OtherVideoMetadata.AddRangeAsync(
            new OtherVideoMetadata { OtherVideoId = otherVideo1.Id, Title = "Vinheta de Abertura HD" },
            new OtherVideoMetadata { OtherVideoId = otherVideo2.Id, Title = "Comercial de Encerramento" });
        await dbContext.SaveChangesAsync();

        var searchHandler = new SearchCommercialMediaItemsHandler(_repository);

        // Busca específica
        var results = await searchHandler.Handle(new SearchCommercialMediaItems("Abertura"), CancellationToken.None);
        results.Count.ShouldBe(1);
        results[0].MediaItemId.ShouldBe(otherVideo1.Id);
        results[0].Name.ShouldBe("Vinheta de Abertura HD");

        // Busca vazia (retorna todos)
        var allResults = await searchHandler.Handle(new SearchCommercialMediaItems(""), CancellationToken.None);
        allResults.Count.ShouldBe(2);
    }

    [Test]
    public async Task DeleteCommercialPreset_Should_Remove_Preset()
    {
        await using TvContext dbContext = _contextFactory.CreateDbContext();
        var collection = new Collection { Name = "Coleção Deletar" };
        await dbContext.Collections.AddAsync(collection);
        await dbContext.SaveChangesAsync();

        var preset = new CommercialPreset
        {
            Name = "Preset Para Deletar",
            Kind = CommercialKind.Filler,
            CollectionId = collection.Id
        };
        await dbContext.CommercialPresets.AddAsync(preset);
        await dbContext.SaveChangesAsync();

        var deleteHandler = new DeleteCommercialPresetHandler(_repository);
        await deleteHandler.Handle(new DeleteCommercialPreset(preset.Id), CancellationToken.None);

        await using TvContext verifyContext = _contextFactory.CreateDbContext();
        var exists = await verifyContext.CommercialPresets.AnyAsync(p => p.Id == preset.Id);
        exists.ShouldBeFalse();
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
