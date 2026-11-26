using System.IO.Abstractions;
using System.Runtime.InteropServices;
using ErsatzTV.Application.Streaming;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using LanguageExt;
using NSubstitute;
using NUnit.Framework;
using Shouldly;
using Testably.Abstractions.Testing;

namespace ErsatzTV.Tests.Streaming;

[TestFixture]
[NonParallelizable]
public class NextChannelHandlerBaseTests
{
    private static string ExecutableName =>
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? "ersatztv-channel.exe"
            : "ersatztv-channel";

    private static string GetExpectedFallbackFolder()
    {
        string processFileName = Environment.ProcessPath ?? string.Empty;
        string processExecutable = Path.GetFileNameWithoutExtension(processFileName);
        string? fallbackFolder = Path.GetDirectoryName(processFileName);
        if (string.IsNullOrWhiteSpace(fallbackFolder) ||
            "dotnet".Equals(processExecutable, StringComparison.OrdinalIgnoreCase))
        {
            fallbackFolder = AppContext.BaseDirectory;
        }

        return fallbackFolder;
    }

    [Test]
    public async Task ChannelBinaryMustExist_ShouldPreferDatabaseOverEnvAndDefault()
    {
        string? previousEnv = Environment.GetEnvironmentVariable("ETV_NEXT_FOLDER");
        try
        {
            var fs = new MockFileSystem();
            string dbBinary = fs.Path.GetFullPath(fs.Path.Combine("db_engine", "my-custom-engine.exe"));
            string envFolder = fs.Path.GetFullPath("env_engine");
            string envBinary = fs.Path.Combine(envFolder, ExecutableName);
            string fallbackBinary = fs.Path.Combine(GetExpectedFallbackFolder(), ExecutableName);

            fs.Initialize()
                .WithFile(dbBinary)
                .WithFile(envBinary)
                .WithFile(fallbackBinary);

            Environment.SetEnvironmentVariable("ETV_NEXT_FOLDER", envFolder);

            var repo = Substitute.For<IConfigElementRepository>();
            repo.GetValue<string>(
                    Arg.Is<ConfigElementKey>(k => k.Key == ConfigElementKey.ChannelEnginePath.Key),
                    Arg.Any<CancellationToken>())
                .Returns(Option<string>.Some(dbBinary));

            var handler = new TestNextChannelHandler(fs, repo);
            Validation<BaseError, string> result = await handler.ResolveAsync();

            result.IsSuccess.ShouldBeTrue();
            result.SuccessToSeq().Head().ShouldBe(dbBinary);
        }
        finally
        {
            Environment.SetEnvironmentVariable("ETV_NEXT_FOLDER", previousEnv);
        }
    }

    [Test]
    public async Task ChannelBinaryMustExist_ShouldResolveExecutableInsideDatabaseFolder()
    {
        string? previousEnv = Environment.GetEnvironmentVariable("ETV_NEXT_FOLDER");
        try
        {
            var fs = new MockFileSystem();
            string dbFolder = fs.Path.GetFullPath("db_folder");
            string dbBinary = fs.Path.Combine(dbFolder, ExecutableName);

            fs.Initialize().WithFile(dbBinary);
            Environment.SetEnvironmentVariable("ETV_NEXT_FOLDER", null);

            var repo = Substitute.For<IConfigElementRepository>();
            repo.GetValue<string>(
                    Arg.Is<ConfigElementKey>(k => k.Key == ConfigElementKey.ChannelEnginePath.Key),
                    Arg.Any<CancellationToken>())
                .Returns(Option<string>.Some(dbFolder));

            var handler = new TestNextChannelHandler(fs, repo);
            Validation<BaseError, string> result = await handler.ResolveAsync();

            result.IsSuccess.ShouldBeTrue();
            result.SuccessToSeq().Head().ShouldBe(dbBinary);
        }
        finally
        {
            Environment.SetEnvironmentVariable("ETV_NEXT_FOLDER", previousEnv);
        }
    }

    [Test]
    public async Task ChannelBinaryMustExist_ShouldPreferEnvOverDefaultWhenDatabaseIsEmpty()
    {
        string? previousEnv = Environment.GetEnvironmentVariable("ETV_NEXT_FOLDER");
        try
        {
            var fs = new MockFileSystem();
            string envFolder = fs.Path.GetFullPath("env_engine");
            string envBinary = fs.Path.Combine(envFolder, ExecutableName);
            string fallbackBinary = fs.Path.Combine(GetExpectedFallbackFolder(), ExecutableName);

            fs.Initialize()
                .WithFile(envBinary)
                .WithFile(fallbackBinary);

            Environment.SetEnvironmentVariable("ETV_NEXT_FOLDER", envFolder);

            var repo = Substitute.For<IConfigElementRepository>();
            repo.GetValue<string>(ConfigElementKey.ChannelEnginePath, Arg.Any<CancellationToken>())
                .Returns(Option<string>.None);

            var handler = new TestNextChannelHandler(fs, repo);
            Validation<BaseError, string> result = await handler.ResolveAsync();

            result.IsSuccess.ShouldBeTrue();
            result.SuccessToSeq().Head().ShouldBe(envBinary);
        }
        finally
        {
            Environment.SetEnvironmentVariable("ETV_NEXT_FOLDER", previousEnv);
        }
    }

    [Test]
    public async Task ChannelBinaryMustExist_ShouldFallbackToDefaultWhenDatabaseAndEnvAreEmpty()
    {
        string? previousEnv = Environment.GetEnvironmentVariable("ETV_NEXT_FOLDER");
        try
        {
            var fs = new MockFileSystem();
            string fallbackBinary = fs.Path.Combine(GetExpectedFallbackFolder(), ExecutableName);

            fs.Initialize().WithFile(fallbackBinary);
            Environment.SetEnvironmentVariable("ETV_NEXT_FOLDER", null);

            var repo = Substitute.For<IConfigElementRepository>();
            repo.GetValue<string>(ConfigElementKey.ChannelEnginePath, Arg.Any<CancellationToken>())
                .Returns(Option<string>.None);

            var handler = new TestNextChannelHandler(fs, repo);
            Validation<BaseError, string> result = await handler.ResolveAsync();

            result.IsSuccess.ShouldBeTrue();
            result.SuccessToSeq().Head().ShouldBe(fallbackBinary);
        }
        finally
        {
            Environment.SetEnvironmentVariable("ETV_NEXT_FOLDER", previousEnv);
        }
    }

    [Test]
    public async Task ChannelBinaryMustExist_WhenDatabasePathDoesNotExist_ShouldReturnErrorWithoutFallback()
    {
        string? previousEnv = Environment.GetEnvironmentVariable("ETV_NEXT_FOLDER");
        try
        {
            var fs = new MockFileSystem();
            string missingDbBinary = fs.Path.GetFullPath(fs.Path.Combine("db_engine", "missing-engine.exe"));
            string envFolder = fs.Path.GetFullPath("env_engine");
            string envBinary = fs.Path.Combine(envFolder, ExecutableName);
            string fallbackBinary = fs.Path.Combine(GetExpectedFallbackFolder(), ExecutableName);

            fs.Initialize()
                .WithFile(envBinary)
                .WithFile(fallbackBinary);

            Environment.SetEnvironmentVariable("ETV_NEXT_FOLDER", envFolder);

            var repo = Substitute.For<IConfigElementRepository>();
            repo.GetValue<string>(
                    Arg.Is<ConfigElementKey>(k => k.Key == ConfigElementKey.ChannelEnginePath.Key),
                    Arg.Any<CancellationToken>())
                .Returns(Option<string>.Some(missingDbBinary));

            var handler = new TestNextChannelHandler(fs, repo);
            Validation<BaseError, string> result = await handler.ResolveAsync();

            result.IsFail.ShouldBeTrue();
            result.FailToSeq().Head().Value.ShouldContain("does not exist");
        }
        finally
        {
            Environment.SetEnvironmentVariable("ETV_NEXT_FOLDER", previousEnv);
        }
    }

    [Test]
    public async Task ChannelBinaryMustExist_WhenEnvPathDoesNotExist_ShouldReturnErrorWithoutFallback()
    {
        string? previousEnv = Environment.GetEnvironmentVariable("ETV_NEXT_FOLDER");
        try
        {
            var fs = new MockFileSystem();
            string missingEnvFolder = fs.Path.GetFullPath("missing_env_engine");
            string fallbackBinary = fs.Path.Combine(GetExpectedFallbackFolder(), ExecutableName);

            fs.Initialize().WithFile(fallbackBinary);
            Environment.SetEnvironmentVariable("ETV_NEXT_FOLDER", missingEnvFolder);

            var repo = Substitute.For<IConfigElementRepository>();
            repo.GetValue<string>(
                    Arg.Is<ConfigElementKey>(k => k.Key == ConfigElementKey.ChannelEnginePath.Key),
                    Arg.Any<CancellationToken>())
                .Returns(Option<string>.None);

            var handler = new TestNextChannelHandler(fs, repo);
            Validation<BaseError, string> result = await handler.ResolveAsync();

            result.IsFail.ShouldBeTrue();
            result.FailToSeq().Head().Value.ShouldContain("ETV_NEXT_FOLDER");
        }
        finally
        {
            Environment.SetEnvironmentVariable("ETV_NEXT_FOLDER", previousEnv);
        }
    }

    [Test]
    public async Task ChannelBinaryMustExist_WhenNoBinaryExistsAnywhere_ShouldReturnError()
    {
        string? previousEnv = Environment.GetEnvironmentVariable("ETV_NEXT_FOLDER");
        try
        {
            var fs = new MockFileSystem();
            Environment.SetEnvironmentVariable("ETV_NEXT_FOLDER", null);

            var repo = Substitute.For<IConfigElementRepository>();
            repo.GetValue<string>(ConfigElementKey.ChannelEnginePath, Arg.Any<CancellationToken>())
                .Returns(Option<string>.None);

            var handler = new TestNextChannelHandler(fs, repo);
            Validation<BaseError, string> result = await handler.ResolveAsync();

            result.IsFail.ShouldBeTrue();
            result.FailToSeq().Head().Value.ShouldContain("does not exist");
        }
        finally
        {
            Environment.SetEnvironmentVariable("ETV_NEXT_FOLDER", previousEnv);
        }
    }

    private sealed class TestNextChannelHandler(
        IFileSystem fileSystem,
        IConfigElementRepository configElementRepository)
        : NextChannelHandlerBase(fileSystem, configElementRepository)
    {
        public Task<Validation<BaseError, string>> ResolveAsync(CancellationToken cancellationToken = default) =>
            ChannelBinaryMustExist(cancellationToken);
    }
}
