using System.CommandLine.Parsing;
using System.IO.Abstractions;
using System.Threading.Channels;
using ErsatzTV.Application.Channels;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.Playouts;

public class UpdateScriptedPlayoutHandler(
    IPlayoutRepository playoutRepository,
    ChannelWriter<IBackgroundServiceRequest> workerChannel,
    IFileSystem fileSystem)
    : IRequestHandler<UpdateScriptedPlayout, Either<BaseError, PlayoutNameViewModel>>
{
    public async Task<Either<BaseError, PlayoutNameViewModel>> Handle(
        UpdateScriptedPlayout request,
        CancellationToken cancellationToken)
    {
        Validation<BaseError, Playout> validation = await Validate(request, cancellationToken);
        return await validation.Apply(playout => ApplyUpdateRequest(request, playout, cancellationToken));
    }

    private async Task<PlayoutNameViewModel> ApplyUpdateRequest(
        UpdateScriptedPlayout request,
        Playout playout,
        CancellationToken cancellationToken)
    {
        playout.ScheduleFile = request.ScheduleFile;

        if (await playoutRepository.UpdateScheduleFile(playout.Id, request.ScheduleFile, cancellationToken))
        {
            await workerChannel.WriteAsync(new RefreshChannelData(playout.Channel.Number), cancellationToken);
        }

        return new PlayoutNameViewModel(
            playout.Id,
            playout.ScheduleKind,
            playout.Channel.Name,
            playout.Channel.Number,
            playout.Channel.PlayoutMode,
            playout.ProgramSchedule?.Name ?? string.Empty,
            playout.ScheduleFile,
            playout.DailyRebuildTime,
            playout.BuildStatus,
            ChannelId: playout.ChannelId);
    }

    private async Task<Validation<BaseError, Playout>> Validate(
        UpdateScriptedPlayout request,
        CancellationToken cancellationToken) =>
        (ValidateScheduleFile(request), await PlayoutMustExist(request, cancellationToken))
        .Apply((_, playout) => playout);

    private Validation<BaseError, string> ValidateScheduleFile(UpdateScriptedPlayout request)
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

    private Task<Validation<BaseError, Playout>> PlayoutMustExist(
        UpdateScriptedPlayout updatePlayout,
        CancellationToken cancellationToken) =>
        playoutRepository.GetByIdWithChannelAndSchedule(updatePlayout.PlayoutId, cancellationToken)
            .Map(o => o.ToValidation<BaseError>("Playout does not exist."));
}
