using System;
using System.Globalization;
using System.IO.Abstractions;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Application.Streaming;
using ErsatzTV.Controllers;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Errors;
using ErsatzTV.Core.Interfaces.Scheduling;
using ErsatzTV.Core.Interfaces.Streaming;
using ErsatzTV.Core.Scheduling;
using ErsatzTV.Core.Security;
using LanguageExt;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Tests.Controllers;

[TestFixture]
public class GetFallbackPlayoutJsonTests
{
    [Test]
    public async Task Handler_WhenFallbackNotLocated_ShouldReturnNone()
    {
        var fallbackService = Substitute.For<IFallbackPlayoutService>();
        var converter = Substitute.For<IPlayoutItemConverter>();

        fallbackService.CheckForFallback("1", Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Either<BaseError, PlayoutItemWithPath>.Left(new UnableToLocatePlayoutItem()));

        var handler = new GetFallbackPlayoutJsonHandler(fallbackService, converter);

        Option<Core.Next.PlayoutItem> result =
            await handler.Handle(new GetFallbackPlayoutJson("1", DateTimeOffset.UtcNow), CancellationToken.None);

        result.IsNone.ShouldBeTrue();
        await converter.DidNotReceive().ToNext(Arg.Any<string>(), Arg.Any<PlayoutItem>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Handler_WhenFallbackLocated_ShouldConvertToNextPlayoutItem()
    {
        var fallbackService = Substitute.For<IFallbackPlayoutService>();
        var converter = Substitute.For<IPlayoutItemConverter>();

        var playoutItem = new PlayoutItem { Id = 123 };
        var expectedNext = new Core.Next.PlayoutItem();

        fallbackService.CheckForFallback("1", Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Either<BaseError, PlayoutItemWithPath>.Right(new PlayoutItemWithPath(playoutItem, "video.mp4")));

        converter.ToNext("1", playoutItem, Arg.Any<CancellationToken>())
            .Returns(Option<Core.Next.PlayoutItem>.Some(expectedNext));

        var handler = new GetFallbackPlayoutJsonHandler(fallbackService, converter);

        Option<Core.Next.PlayoutItem> result =
            await handler.Handle(new GetFallbackPlayoutJson("1", DateTimeOffset.UtcNow), CancellationToken.None);

        result.IsSome.ShouldBeTrue();
        ((Core.Next.PlayoutItem)result).ShouldBeSameAs(expectedNext);
    }

    [Test]
    public async Task InternalController_GetFallbackPlayoutJson_WhenMediatorReturnsItem_ShouldReturnJsonContent()
    {
        var mediator = Substitute.For<IMediator>();
        var fileSystem = Substitute.For<IFileSystem>();
        var nextItem = new Core.Next.PlayoutItem();

        mediator.Send(Arg.Is<GetFallbackPlayoutJson>(q => q.ChannelNumber == "1"), Arg.Any<CancellationToken>())
            .Returns(Option<Core.Next.PlayoutItem>.Some(nextItem));

        var controller = new InternalController(
            Substitute.For<IGraphicsEngine>(),
            mediator,
            fileSystem,
            NullLogger<InternalController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        DateTimeOffset expires = DateTimeOffset.UtcNow.AddMinutes(5);
        string sig = InternalUrlSigner.Sign(expires, "fallback");
        controller.Request.Headers["x-etv-channel"] = "1";
        controller.Request.Headers["x-etv-now"] = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);

        IActionResult result = await controller.GetFallbackPlayoutJson(
            expires.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
            sig,
            CancellationToken.None);

        var content = result.ShouldBeOfType<ContentResult>();
        content.ContentType.ShouldBe("application/json");
    }
}
