using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using ErsatzTV.Application;
using ErsatzTV.Application.Libraries;
using ErsatzTV.Application.MediaSources;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Locking;
using ErsatzTV.Core.Interfaces.Repositories;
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

namespace ErsatzTV.Tests.Libraries;

[TestFixture]
public class LibrariesHandlerTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private ILibraryRepository _libraryRepository;
    private System.Threading.Channels.Channel<IScannerBackgroundServiceRequest> _scannerChannel;
    private IEntityLocker _entityLocker;
    private ISearchIndex _searchIndex;

    private static string TestRootPath => OperatingSystem.IsWindows() ? @"C:\Media\TestMovies" : "/media/testmovies";
    private static string UpdatedTestRootPath => OperatingSystem.IsWindows() ? @"C:\Media\UpdatedMovies" : "/media/updatedmovies";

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
        _libraryRepository = new LibraryRepository(NSubstitute.Substitute.For<System.IO.Abstractions.IFileSystem>(), _contextFactory);

        await using TvContext dbContext = _contextFactory.CreateDbContext();
        await dbContext.Database.EnsureCreatedAsync();

        // Insere LocalMediaSource necessário para CreateLocalLibrary
        await dbContext.LocalMediaSources.AddAsync(new LocalMediaSource { Id = 1 });
        await dbContext.SaveChangesAsync();

        _scannerChannel = System.Threading.Channels.Channel.CreateUnbounded<IScannerBackgroundServiceRequest>();
        _entityLocker = Substitute.For<IEntityLocker>();
        _entityLocker.LockLibrary(Arg.Any<int>()).Returns(true);
        _searchIndex = Substitute.For<ISearchIndex>();
    }

    [TearDown]
    public async Task TearDown()
    {
        _searchIndex?.Dispose();
        await _connection.DisposeAsync();
    }

    [Test]
    public async Task Create_LocalLibrary_Should_Persist_And_Return_ViewModel()
    {
        var handler = new CreateLocalLibraryHandler(_scannerChannel.Writer, _entityLocker, _libraryRepository);
        var request = new CreateLocalLibrary("Filmes de Teste", LibraryMediaKind.Movies, new List<string> { TestRootPath });

        Either<BaseError, LocalLibraryViewModel> result = await handler.Handle(request, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        LocalLibraryViewModel vm = result.RightToSeq().Head();
        vm.Id.ShouldBeGreaterThan(0);
        vm.Name.ShouldBe("Filmes de Teste");
        vm.MediaKind.ShouldBe(LibraryMediaKind.Movies);

        await using TvContext dbContext = _contextFactory.CreateDbContext();
        LocalLibrary? entity = await dbContext.LocalLibraries
            .Include(l => l.Paths)
            .FirstOrDefaultAsync(l => l.Id == vm.Id);

        entity.ShouldNotBeNull();
        entity.Name.ShouldBe("Filmes de Teste");
        entity.MediaKind.ShouldBe(LibraryMediaKind.Movies);
        entity.Paths.Count.ShouldBe(1);
        entity.Paths.Head().Path.ShouldBe(TestRootPath);
    }

    [Test]
    public async Task Update_LocalLibrary_Should_Modify_Name_And_Paths()
    {
        var createHandler = new CreateLocalLibraryHandler(_scannerChannel.Writer, _entityLocker, _libraryRepository);
        var createRequest = new CreateLocalLibrary("Filmes Originais", LibraryMediaKind.Movies, new List<string> { TestRootPath });
        Either<BaseError, LocalLibraryViewModel> createResult = await createHandler.Handle(createRequest, CancellationToken.None);
        createResult.IsRight.ShouldBeTrue();
        int libraryId = createResult.RightToSeq().Head().Id;

        var updateHandler = new UpdateLocalLibraryHandler(_scannerChannel.Writer, _entityLocker, _searchIndex, _libraryRepository);
        var updateRequest = new UpdateLocalLibrary(
            libraryId,
            "Filmes Atualizados",
            new List<UpdateLocalLibraryPath> { new(0, UpdatedTestRootPath) });

        Either<BaseError, LocalLibraryViewModel> updateResult = await updateHandler.Handle(updateRequest, CancellationToken.None);

        updateResult.IsRight.ShouldBeTrue();
        LocalLibraryViewModel updatedVm = updateResult.RightToSeq().Head();
        updatedVm.Name.ShouldBe("Filmes Atualizados");

        await using TvContext dbContext = _contextFactory.CreateDbContext();
        LocalLibrary? entity = await dbContext.LocalLibraries
            .Include(l => l.Paths)
            .FirstOrDefaultAsync(l => l.Id == libraryId);

        entity.ShouldNotBeNull();
        entity.Name.ShouldBe("Filmes Atualizados");
        entity.Paths.Count.ShouldBe(1);
        entity.Paths.Head().Path.ShouldBe(UpdatedTestRootPath);
    }

    [Test]
    public async Task Delete_LocalLibrary_Should_Remove_From_Database()
    {
        var createHandler = new CreateLocalLibraryHandler(_scannerChannel.Writer, _entityLocker, _libraryRepository);
        var createRequest = new CreateLocalLibrary("Filmes Para Excluir", LibraryMediaKind.Movies, new List<string> { TestRootPath });
        Either<BaseError, LocalLibraryViewModel> createResult = await createHandler.Handle(createRequest, CancellationToken.None);
        createResult.IsRight.ShouldBeTrue();
        int libraryId = createResult.RightToSeq().Head().Id;

        var deleteHandler = new DeleteLocalLibraryHandler(_libraryRepository, _searchIndex);
        Either<BaseError, LanguageExt.Unit> deleteResult = await deleteHandler.Handle(new DeleteLocalLibrary(libraryId), CancellationToken.None);

        deleteResult.IsRight.ShouldBeTrue();

        await using TvContext dbContext = _contextFactory.CreateDbContext();
        LocalLibrary? entity = await dbContext.LocalLibraries.FirstOrDefaultAsync(l => l.Id == libraryId);
        entity.ShouldBeNull();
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
