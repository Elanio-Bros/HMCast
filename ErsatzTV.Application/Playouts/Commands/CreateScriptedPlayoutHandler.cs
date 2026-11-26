using System.CommandLine.Parsing;
using System.IO.Abstractions;
using System.Threading.Channels;
using ErsatzTV.Application.Channels;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Scheduling;
using Channel = ErsatzTV.Core.Domain.Channel;

namespace ErsatzTV.Application.Playouts;

public class CreateScriptedPlayoutHandler(
    IFileSystem fileSystem,
    ChannelWriter<IBackgroundServiceRequest> channel,
    IPlayoutRepository playoutRepository,
    IChannelRepository channelRepository)
    : IRequestHandler<CreateScriptedPlayout, Either<BaseError, CreatePlayoutResponse>>
{
    public async Task<Either<BaseError, CreatePlayoutResponse>> Handle(
        CreateScriptedPlayout request,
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
        CreateScriptedPlayout request,
        CancellationToken cancellationToken) =>
        (await ValidateChannel(request, cancellationToken), ValidateScheduleFile(request),
            ValidateScheduleKind(request))
        .Apply((ch, yamlFile, scheduleKind) => (
            new Playout
            {
                ChannelId = ch.Id,
                ScheduleFile = yamlFile,
                ScheduleKind = scheduleKind,
                Seed = new Random().Next()
            },
            ch.PlayoutMode));

    private Task<Validation<BaseError, Channel>> ValidateChannel(
        CreateScriptedPlayout createScriptedPlayout,
        CancellationToken cancellationToken) =>
        channelRepository.GetWithPlayouts(createScriptedPlayout.ChannelId, cancellationToken)
            .Map(o => o.ToValidation<BaseError>("Channel does not exist"))
            .BindT(ChannelMustNotHavePlayouts);

    private static Validation<BaseError, Channel> ChannelMustNotHavePlayouts(Channel channel) =>
        Optional(channel.Playouts.Count)
            .Filter(count => count == 0)
            .Map(_ => channel)
            .ToValidation<BaseError>("Channel already has one playout");

    private Validation<BaseError, string> ValidateScheduleFile(CreateScriptedPlayout request)
    {
        var args = CommandLineParser.SplitCommandLine(request.ScheduleFile).ToList();
        if (args.Count == 0)
        {
            return BaseError.New("Scripted schedule does not exist!");
        }

        string scriptFile = args[0];
        if (!fileSystem.File.Exists(scriptFile))
        {
            return BaseError.New("Scripted schedule does not exist!");
        }

        return request.ScheduleFile;
    }

    private static Validation<BaseError, PlayoutScheduleKind> ValidateScheduleKind(
        CreateScriptedPlayout createScriptedPlayout) =>
        Optional(createScriptedPlayout.ScheduleKind)
            .Filter(scheduleKind => scheduleKind == PlayoutScheduleKind.Scripted)
            .ToValidation<BaseError>("[ScheduleKind] must be Scripted");
}
