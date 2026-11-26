using System;
using System.Collections.Generic;
using System.Data.Common;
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
using ErsatzTV.Infrastructure;
using ErsatzTV.Infrastructure.Data;
using ErsatzTV.Infrastructure.Data.Repositories;
using LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Tests.Libraries;

[TestFixture]
public class ScanFolderTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private ILibraryRepository _libraryRepository;
    private System.Threading.Channels.Channel<IScannerBackgroundServiceRequest> _scannerChannel;
    private IEntityLocker _entityLocker;
    private TestLogger<ScanFolderHandler> _logger;

    private static string TestRootPath => OperatingSystem.IsWindows() ? @"C:\Media\TestMovies" : "/media/testmovies";
    private static string TestFolderPath => OperatingSystem.IsWindows() ? @"C:\Media\TestMovies\Action" : "/media/testmovies/action";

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

        var mediaSource = new LocalMediaSource { Id = 1 };
        await dbContext.LocalMediaSources.AddAsync(mediaSource);

        var library = new LocalLibrary
        {
            Id = 1,
            Name = "Filmes de Teste",
            MediaKind = LibraryMediaKind.Movies,
            MediaSourceId = 1,
            Paths = new List<LibraryPath>()
        };
        await dbContext.LocalLibraries.AddAsync(library);

        var path = new LibraryPath
        {
            Id = 1,
            LibraryId = 1,
            Path = TestRootPath,
            LibraryFolders = new List<LibraryFolder>()
        };
        await dbContext.LibraryPaths.AddAsync(path);

        var folder = new LibraryFolder
        {
            Id = 10,
            LibraryPathId = 1,
            Path = TestFolderPath
        };
        await dbContext.LibraryFolders.AddAsync(folder);

        await dbContext.SaveChangesAsync();

        _scannerChannel = System.Threading.Channels.Channel.CreateUnbounded<IScannerBackgroundServiceRequest>();
        _entityLocker = Substitute.For<IEntityLocker>();
        _entityLocker.LockLibrary(Arg.Any<int>()).Returns(true);
        _logger = new TestLogger<ScanFolderHandler>();
    }

    [TearDown]
    public async Task TearDown()
    {
        await _connection.DisposeAsync();
    }

    [Test]
    public async Task ScanFolder_When_Valid_Folder_Should_Queue_Scan_Log_And_Return_Success()
    {
        var handler = new ScanFolderHandler(_libraryRepository, _scannerChannel.Writer, _entityLocker, _logger);
        var request = new ScanFolder(1, 10);

        Either<BaseError, string> result = await handler.Handle(request, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        string message = result.RightToSeq().Head();
        message.ShouldBe($"Scanning folder {TestFolderPath}");

        _entityLocker.Received(1).LockLibrary(1);

        _scannerChannel.Reader.TryRead(out IScannerBackgroundServiceRequest? queuedRequest).ShouldBeTrue();
        queuedRequest.ShouldNotBeNull();
        queuedRequest.ShouldBeOfType<ForceScanLocalLibrary>();
        ((ForceScanLocalLibrary)queuedRequest).LibraryId.ShouldBe(1);

        _logger.Messages.ShouldContain(m => m.Contains($"Scanning folder {TestFolderPath} (id: 10) in library 1"));
    }

    [Test]
    public async Task ScanFolder_When_Library_Does_Not_Exist_Should_Return_Error()
    {
        var handler = new ScanFolderHandler(_libraryRepository, _scannerChannel.Writer, _entityLocker, _logger);
        var request = new ScanFolder(999, 10);

        Either<BaseError, string> result = await handler.Handle(request, CancellationToken.None);

        result.IsLeft.ShouldBeTrue();
        result.LeftToSeq().Head().Value.ShouldContain("Library 999 does not exist");
    }

    [Test]
    public async Task ScanFolder_When_Folder_Does_Not_Exist_Should_Return_Error()
    {
        var handler = new ScanFolderHandler(_libraryRepository, _scannerChannel.Writer, _entityLocker, _logger);
        var request = new ScanFolder(1, 999);

        Either<BaseError, string> result = await handler.Handle(request, CancellationToken.None);

        result.IsLeft.ShouldBeTrue();
        result.LeftToSeq().Head().Value.ShouldContain("Folder 999 does not exist");
    }

    [Test]
    public async Task ScanFolder_When_Folder_Belongs_To_Another_Library_Should_Return_Error()
    {
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var otherLibrary = new LocalLibrary
            {
                Id = 2,
                Name = "Outra Biblioteca",
                MediaKind = LibraryMediaKind.Movies,
                MediaSourceId = 1
            };
            await dbContext.LocalLibraries.AddAsync(otherLibrary);
            await dbContext.SaveChangesAsync();
        }

        var handler = new ScanFolderHandler(_libraryRepository, _scannerChannel.Writer, _entityLocker, _logger);
        var request = new ScanFolder(2, 10);

        Either<BaseError, string> result = await handler.Handle(request, CancellationToken.None);

        result.IsLeft.ShouldBeTrue();
        result.LeftToSeq().Head().Value.ShouldContain("Folder 10 does not belong to library 2");
    }

    [Test]
    public async Task ScanFolder_When_Library_Already_Locked_Should_Return_Error()
    {
        _entityLocker.LockLibrary(1).Returns(false);

        var handler = new ScanFolderHandler(_libraryRepository, _scannerChannel.Writer, _entityLocker, _logger);
        var request = new ScanFolder(1, 10);

        Either<BaseError, string> result = await handler.Handle(request, CancellationToken.None);

        result.IsLeft.ShouldBeTrue();
        result.LeftToSeq().Head().Value.ShouldContain("Library 1 is already being scanned");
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

    private sealed class TestLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = new();

        public IDisposable BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Messages.Add(formatter(state, exception));
        }

        private sealed class NullScope : IDisposable
        {
            public static NullScope Instance { get; } = new();
            public void Dispose() { }
        }
    }
}
