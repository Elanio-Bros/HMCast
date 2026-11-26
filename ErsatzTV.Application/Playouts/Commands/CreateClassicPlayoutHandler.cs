using System.Threading.Channels;
using ErsatzTV.Application.Channels;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Scheduling;
using Channel = ErsatzTV.Core.Domain.Channel;

namespace ErsatzTV.Application.Playouts;

public class CreateClassicPlayoutHandler(
    ChannelWriter<IBackgroundServiceRequest> channel,
    IPlayoutRepository playoutRepository,
    IChannelRepository channelRepository,
    IProgramScheduleRepository programScheduleRepository)
    : IRequestHandler<CreateClassicPlayout, Either<BaseError, CreatePlayoutResponse>>
{
    public async Task<Either<BaseError, CreatePlayoutResponse>> Handle(
        CreateClassicPlayout request,
        CancellationToken cancellationToken)
    {
        Validation<BaseError, (Playout Playout, ChannelPlayoutMode PlayoutMode)> validation =
            await Validate(request, cancellationToken);
        return await validation.Apply(result => PersistPlayout(result.Playout, result.PlayoutMode, cancellationToken));
    }

    private async Task<CreatePlayoutResponse> PersistPlayout(
        Playout playout,
        ChannelPlayoutMode playoutMode,
        CancellationToken cancellationToken)
    {
        await playoutRepository.Create(playout, cancellationToken);
        await channel.WriteAsync(new BuildPlayout(playout.Id, PlayoutBuildMode.Reset), cancellationToken);
        if (playoutMode is ChannelPlayoutMode.OnDemand)
        {
            await channel.WriteAsync(
                new TimeShiftOnDemandPlayout(playout.Id, DateTimeOffset.Now, false),
                cancellationToken);
        }

        await channel.WriteAsync(new RefreshChannelList(), cancellationToken);
        return new CreatePlayoutResponse(playout.Id);
    }

    private async Task<Validation<BaseError, (Playout Playout, ChannelPlayoutMode PlayoutMode)>> Validate(
        CreateClassicPlayout request,
        CancellationToken cancellationToken) =>
        (await ValidateChannel(request, cancellationToken),
            await ValidateProgramSchedule(request, cancellationToken),
            ValidateScheduleKind(request))
        .Apply((ch, programSchedule, scheduleKind) => (
            new Playout
            {
                ChannelId = ch.Id,
                ProgramScheduleId = programSchedule.Id,
                ScheduleKind = scheduleKind
            },
            ch.PlayoutMode));

    private Task<Validation<BaseError, Channel>> ValidateChannel(
        CreateClassicPlayout createClassicPlayout,
        CancellationToken cancellationToken) =>
        channelRepository.GetWithPlayouts(createClassicPlayout.ChannelId, cancellationToken)
            .Map(o => o.ToValidation<BaseError>("Channel does not exist"))
            .BindT(ChannelMustNotHavePlayouts);

    private static Validation<BaseError, Channel> ChannelMustNotHavePlayouts(Channel channel) =>
        Optional(channel.Playouts.Count)
            .Filter(count => count == 0)
            .Map(_ => channel)
            .ToValidation<BaseError>("Channel already has one playout");

    private Task<Validation<BaseError, ProgramSchedule>> ValidateProgramSchedule(
        CreateClassicPlayout createClassicPlayout,
        CancellationToken cancellationToken) =>
        programScheduleRepository.GetByIdWithItems(createClassicPlayout.ProgramScheduleId, cancellationToken)
            .Map(o => o.ToValidation<BaseError>("Program schedule does not exist"))
            .BindT(ProgramScheduleMustHaveItems);

    private static Validation<BaseError, ProgramSchedule> ProgramScheduleMustHaveItems(
        ProgramSchedule programSchedule) =>
        Optional(programSchedule)
            .Filter(ps => ps.Items.Count != 0)
            .ToValidation<BaseError>("Program schedule must have items");

    private static Validation<BaseError, PlayoutScheduleKind> ValidateScheduleKind(
        CreateClassicPlayout createClassicPlayout) =>
        Optional(createClassicPlayout.ScheduleKind)
            .Filter(scheduleKind => scheduleKind == PlayoutScheduleKind.Classic)
            .ToValidation<BaseError>("[ScheduleKind] must be Classic");
}
