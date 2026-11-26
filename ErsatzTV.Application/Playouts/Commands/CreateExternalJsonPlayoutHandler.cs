using System.IO.Abstractions;
using System.Threading.Channels;
using ErsatzTV.Application.Channels;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Scheduling;
using Channel = ErsatzTV.Core.Domain.Channel;

namespace ErsatzTV.Application.Playouts;

public class CreateExternalJsonPlayoutHandler(
    IFileSystem fileSystem,
    ChannelWriter<IBackgroundServiceRequest> channel,
    IPlayoutRepository playoutRepository,
    IChannelRepository channelRepository)
    : IRequestHandler<CreateExternalJsonPlayout, Either<BaseError, CreatePlayoutResponse>>
{
    public async Task<Either<BaseError, CreatePlayoutResponse>> Handle(
        CreateExternalJsonPlayout request,
        CancellationToken cancellationToken)
    {
        Validation<BaseError, Playout> validation = await Validate(request, cancellationToken);
        return await validation.Apply(playout => PersistPlayout(playout, cancellationToken));
    }

    private async Task<CreatePlayoutResponse> PersistPlayout(Playout playout, CancellationToken cancellationToken)
    {
        await playoutRepository.Create(playout, cancellationToken);
        await channel.WriteAsync(new BuildPlayout(playout.Id, PlayoutBuildMode.Reset), cancellationToken);
        await channel.WriteAsync(new RefreshChannelList(), cancellationToken);
        return new CreatePlayoutResponse(playout.Id);
    }

    private async Task<Validation<BaseError, Playout>> Validate(
        CreateExternalJsonPlayout request,
        CancellationToken cancellationToken) =>
        (await ValidateChannel(request, cancellationToken), ValidateExternalJsonFile(request), ValidateScheduleKind(request))
        .Apply((ch, externalJsonFile, scheduleKind) => new Playout
        {
            ChannelId = ch.Id,
            ScheduleFile = externalJsonFile,
            ScheduleKind = scheduleKind
        });

    private Task<Validation<BaseError, Channel>> ValidateChannel(
        CreateExternalJsonPlayout createExternalJsonPlayout,
        CancellationToken cancellationToken) =>
        channelRepository.GetWithPlayouts(createExternalJsonPlayout.ChannelId, cancellationToken)
            .Map(o => o.ToValidation<BaseError>("Channel does not exist"))
            .BindT(ChannelMustNotHavePlayouts);

    private static Validation<BaseError, Channel> ChannelMustNotHavePlayouts(Channel channel) =>
        Optional(channel.Playouts.Count)
            .Filter(count => count == 0)
            .Map(_ => channel)
            .ToValidation<BaseError>("Channel already has one playout");

    private Validation<BaseError, string> ValidateExternalJsonFile(CreateExternalJsonPlayout request)
    {
        if (!fileSystem.File.Exists(request.ScheduleFile))
        {
            return BaseError.New("External Json File does not exist!");
        }

        return request.ScheduleFile;
    }

    private static Validation<BaseError, PlayoutScheduleKind> ValidateScheduleKind(
        CreateExternalJsonPlayout createExternalJsonPlayout) =>
        Optional(createExternalJsonPlayout.ScheduleKind)
            .Filter(scheduleKind => scheduleKind == PlayoutScheduleKind.ExternalJson)
            .ToValidation<BaseError>("[ScheduleKind] must be ExternalJson");
}
