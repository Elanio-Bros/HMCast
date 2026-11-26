using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using LanguageExt;
using MediatR;
using NSubstitute;
using NUnit.Framework;
using Shouldly;
using Unit = LanguageExt.Unit;

namespace ErsatzTV.Tests.Playouts;

[TestFixture]
public class ToggleFuturePlayoutCommandHandlerTests
{
    [Test]
    public async Task Handle_WhenChannelNotFound_ShouldReturnNone()
    {
        var channelRepo = Substitute.For<IChannelRepository>();
        var playoutRepo = Substitute.For<IPlayoutRepository>();
        var mediator = Substitute.For<IMediator>();

        channelRepo.GetByNumberWithPlayoutsAndCalendarRules("99", Arg.Any<CancellationToken>())
            .Returns(Option<Channel>.None);

        var handler = new ToggleFuturePlayoutCommandHandler(channelRepo, playoutRepo, mediator);

        Option<Either<BaseError, ToggleFuturePlayoutResponse>> result =
            await handler.Handle(new ToggleFuturePlayoutCommand("99", true), CancellationToken.None);

        result.IsNone.ShouldBeTrue();
        await playoutRepo.DidNotReceive().Create(Arg.Any<Playout>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Handle_WhenNoFuturePlayoutExists_ShouldConvertSempreAtivo_CreateFuturePlayout_AndUpdateStatus()
    {
        var channelRepo = Substitute.For<IChannelRepository>();
        var playoutRepo = Substitute.For<IPlayoutRepository>();
        var mediator = Substitute.For<IMediator>();

        var alwaysActivePlayout = new Playout
        {
            Id = 10,
            ChannelId = 1,
            CalendarMode = PlayoutCalendarMode.SempreAtivo,
            CalendarRules = []
        };

        var channel = new Channel(Guid.NewGuid())
        {
            Id = 1,
            Number = "1",
            Name = "Canal 1",
            Playouts = [alwaysActivePlayout]
        };

        channelRepo.GetByNumberWithPlayoutsAndCalendarRules("1", Arg.Any<CancellationToken>())
            .Returns(Option<Channel>.Some(channel));

        playoutRepo.Create(Arg.Any<Playout>(), Arg.Any<CancellationToken>())
            .Returns(42);

        mediator.Send(Arg.Is<UpdatePlayoutEnabledStatus>(c => c.PlayoutId == 42 && c.IsEnabled), Arg.Any<CancellationToken>())
            .Returns(Either<BaseError, Unit>.Right(Unit.Default));

        var handler = new ToggleFuturePlayoutCommandHandler(channelRepo, playoutRepo, mediator);

        Option<Either<BaseError, ToggleFuturePlayoutResponse>> result =
            await handler.Handle(new ToggleFuturePlayoutCommand("1", true), CancellationToken.None);

        result.IsSome.ShouldBeTrue();
        var either = (Either<BaseError, ToggleFuturePlayoutResponse>)result;
        either.IsRight.ShouldBeTrue();
        var response = either.RightAsEnumerable().First();
        response.PlayoutId.ShouldBe(42);
        response.IsEnabled.ShouldBeTrue();

        await playoutRepo.Received(1).UpdateUniversalPlayout(
            Arg.Is<Playout>(p => p.Id == 10 && p.CalendarMode == PlayoutCalendarMode.DiasDaSemana),
            Arg.Is<List<PlayoutCalendarRule>>(r => r.Count == 1 && r[0].DaysOfWeek == CalendarDayOfWeek.All),
            Arg.Any<CancellationToken>());

        await playoutRepo.Received(1).Create(
            Arg.Is<Playout>(p => p.ChannelId == 1 && p.CalendarMode == PlayoutCalendarMode.DatasEspecificas && !p.IsEnabled),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Handle_WhenFuturePlayoutExists_ShouldReuseExistingPlayoutId()
    {
        var channelRepo = Substitute.For<IChannelRepository>();
        var playoutRepo = Substitute.For<IPlayoutRepository>();
        var mediator = Substitute.For<IMediator>();

        var existingFuture = new Playout
        {
            Id = 77,
            ChannelId = 1,
            CalendarMode = PlayoutCalendarMode.DatasEspecificas,
            CalendarRules =
            [
                new PlayoutCalendarRule
                {
                    StartDate = DateTimeOffset.Now.AddDays(5),
                    EndDate = DateTimeOffset.Now.AddDays(6)
                }
            ]
        };

        var channel = new Channel(Guid.NewGuid())
        {
            Id = 1,
            Number = "1",
            Name = "Canal 1",
            Playouts = [existingFuture]
        };

        channelRepo.GetByNumberWithPlayoutsAndCalendarRules("1", Arg.Any<CancellationToken>())
            .Returns(Option<Channel>.Some(channel));

        mediator.Send(Arg.Is<UpdatePlayoutEnabledStatus>(c => c.PlayoutId == 77 && !c.IsEnabled), Arg.Any<CancellationToken>())
            .Returns(Either<BaseError, Unit>.Right(Unit.Default));

        var handler = new ToggleFuturePlayoutCommandHandler(channelRepo, playoutRepo, mediator);

        Option<Either<BaseError, ToggleFuturePlayoutResponse>> result =
            await handler.Handle(new ToggleFuturePlayoutCommand("1", false), CancellationToken.None);

        result.IsSome.ShouldBeTrue();
        var either = (Either<BaseError, ToggleFuturePlayoutResponse>)result;
        either.IsRight.ShouldBeTrue();
        either.RightAsEnumerable().First().PlayoutId.ShouldBe(77);
        either.RightAsEnumerable().First().IsEnabled.ShouldBeFalse();

        await playoutRepo.DidNotReceive().Create(Arg.Any<Playout>(), Arg.Any<CancellationToken>());
    }
}
