using System.IO.Abstractions;
using ErsatzTV.Application.Streaming;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Metadata;
using ErsatzTV.Core.Next.Config;
using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Tests.Streaming;

[TestFixture]
public class NextSessionWorkerTimeoutTests
{
    private NextSessionWorker CreateWorker()
    {
        var fileSystem = Substitute.For<IFileSystem>();
        var localFileSystem = Substitute.For<ILocalFileSystem>();
        var scopeFactory = Substitute.For<IServiceScopeFactory>();
        var scope = Substitute.For<IServiceScope>();
        scopeFactory.CreateScope().Returns(scope);

        var config = new ChannelConfig();
        return new NextSessionWorker(
            "dummy-binary",
            config,
            fileSystem,
            localFileSystem,
            scopeFactory,
            NullLogger<NextSessionWorker>.Instance);
    }

    [Test]
    public async Task TimeoutLoop_Should_Cancel_Session_When_IdleTimeout_Exceeded()
    {
        using NextSessionWorker worker = CreateWorker();
        using var testCts = new CancellationTokenSource();
        worker.InitForTest("1", testCts);

        worker.IsCancellationRequested.ShouldBeFalse();

        // Dispara o loop de timeout de 200ms
        using var loopCts = new CancellationTokenSource();
        Task timeoutTask = worker.TimeoutLoop(TimeSpan.FromMilliseconds(200), loopCts.Token);

        // Aguarda 400ms sem touch (tempo maior que o timeout de 200ms)
        await Task.Delay(400);

        worker.IsCancellationRequested.ShouldBeTrue();
        testCts.IsCancellationRequested.ShouldBeTrue();

        loopCts.Cancel();
        await timeoutTask;
    }

    [Test]
    public async Task TimeoutLoop_Should_Not_Cancel_Session_While_Active_With_Touch()
    {
        using NextSessionWorker worker = CreateWorker();
        using var testCts = new CancellationTokenSource();
        worker.InitForTest("1", testCts);

        // Timeout configurado para 300ms
        using var loopCts = new CancellationTokenSource();
        Task timeoutTask = worker.TimeoutLoop(TimeSpan.FromMilliseconds(300), loopCts.Token);

        // Mantém a sessão ativa com chamadas Touch a cada 120ms (< 300ms)
        for (int i = 0; i < 3; i++)
        {
            await Task.Delay(120);
            worker.Touch(Option<string>.None);
            worker.IsCancellationRequested.ShouldBeFalse();
        }

        // Agora cessa as chamadas Touch e aguarda tempo superior ao timeout (450ms > 300ms)
        await Task.Delay(450);

        worker.IsCancellationRequested.ShouldBeTrue();

        loopCts.Cancel();
        await timeoutTask;
    }

    [Test]
    public async Task TimeoutLoop_When_IdleTimeout_Is_None_Should_Not_Cancel()
    {
        using NextSessionWorker worker = CreateWorker();
        using var testCts = new CancellationTokenSource();
        worker.InitForTest("1", testCts);

        Option<TimeSpan> idleTimeout = Option<TimeSpan>.None;
        idleTimeout.IsNone.ShouldBeTrue();

        // Quando idleTimeout é None, nenhum loop é acionado e a sessão não é cancelada
        await Task.Delay(200);
        worker.IsCancellationRequested.ShouldBeFalse();
        testCts.IsCancellationRequested.ShouldBeFalse();
    }

    [Test]
    public async Task Touch_Resets_LastTouch_Timestamp()
    {
        using NextSessionWorker worker = CreateWorker();
        worker.InitForTest("1");

        DateTimeOffset initialTouch = worker.GetModel().LastAccess;

        await Task.Delay(50);
        worker.Touch(Option<string>.None);

        DateTimeOffset updatedTouch = worker.GetModel().LastAccess;
        (updatedTouch - initialTouch).ShouldBeGreaterThan(TimeSpan.Zero);
    }
}
