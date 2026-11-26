using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using MediatR;

namespace ErsatzTV.Application.Playouts;

public class ToggleFuturePlayoutCommandHandler(
    IChannelRepository channelRepository,
    IPlayoutRepository playoutRepository,
    IMediator mediator)
    : IRequestHandler<ToggleFuturePlayoutCommand, Option<Either<BaseError, ToggleFuturePlayoutResponse>>>
{
    public async Task<Option<Either<BaseError, ToggleFuturePlayoutResponse>>> Handle(
        ToggleFuturePlayoutCommand request,
        CancellationToken cancellationToken)
    {
        Option<Channel> maybeChannel =
            await channelRepository.GetByNumberWithPlayoutsAndCalendarRules(request.ChannelNumber, cancellationToken);

        if (maybeChannel.IsNone)
        {
            return None;
        }

        var channel = (Channel)maybeChannel;

        // Se houver playouts 24/7 (SempreAtivo), ajusta para DiasDaSemana para permitir coexistência por precedência
        foreach (Playout p in channel.Playouts.Where(p => p.CalendarMode == PlayoutCalendarMode.SempreAtivo))
        {
            p.CalendarMode = PlayoutCalendarMode.DiasDaSemana;
            List<PlayoutCalendarRule> rules =
            [
                new()
                {
                    DaysOfWeek = CalendarDayOfWeek.All,
                    DailyStartTime = TimeSpan.Zero,
                    DailyEndTime = TimeSpan.FromMinutes(23 * 60 + 59)
                }
            ];
            p.CalendarRules = rules;
            await playoutRepository.UpdateUniversalPlayout(p, rules, cancellationToken);
        }

        Playout futurePlayout = channel.Playouts.FirstOrDefault(p =>
            p.CalendarMode == PlayoutCalendarMode.DatasEspecificas &&
            p.CalendarRules.Any(r => r.StartDate.HasValue && r.StartDate.Value > DateTimeOffset.Now.AddDays(2)));

        int futurePlayoutId;
        if (futurePlayout == null)
        {
            futurePlayout = new Playout
            {
                ChannelId = channel.Id,
                PlayoutMode = ChannelPlayoutMode.Continuous,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                ScheduleKind = PlayoutScheduleKind.Sequential,
                CalendarMode = PlayoutCalendarMode.DatasEspecificas,
                DaysToBuild = 2,
                IsEnabled = false,
                CalendarRules =
                [
                    new PlayoutCalendarRule
                    {
                        StartDate = DateTimeOffset.Now.AddDays(7),
                        EndDate = DateTimeOffset.Now.AddDays(8)
                    }
                ]
            };
            futurePlayoutId = await playoutRepository.Create(futurePlayout, cancellationToken);
        }
        else
        {
            futurePlayoutId = futurePlayout.Id;
        }

        Either<BaseError, Unit> result = await mediator.Send(
            new UpdatePlayoutEnabledStatus(futurePlayoutId, request.Enabled),
            cancellationToken);

        return result.Map(_ => new ToggleFuturePlayoutResponse(futurePlayoutId, request.Enabled));
    }
}
