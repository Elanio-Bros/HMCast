using System.Threading.Channels;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Scheduling;
using static ErsatzTV.Application.ProgramSchedules.Mapper;

namespace ErsatzTV.Application.ProgramSchedules;

public class AddProgramScheduleItemHandler : ProgramScheduleItemCommandBase,
    IRequestHandler<AddProgramScheduleItem, Either<BaseError, ProgramScheduleItemViewModel>>
{
    private readonly ChannelWriter<IBackgroundServiceRequest> _channel;
    private readonly IProgramScheduleRepository _programScheduleRepository;

    public AddProgramScheduleItemHandler(
        IProgramScheduleRepository programScheduleRepository,
        ChannelWriter<IBackgroundServiceRequest> channel)
    {
        _programScheduleRepository = programScheduleRepository;
        _channel = channel;
    }

    public async Task<Either<BaseError, ProgramScheduleItemViewModel>> Handle(
        AddProgramScheduleItem request,
        CancellationToken cancellationToken)
    {
        Validation<BaseError, ProgramSchedule> validation = await Validate(request, cancellationToken);
        return await validation.Apply(ps => PersistItem(request, ps, cancellationToken));
    }

    private async Task<ProgramScheduleItemViewModel> PersistItem(
        AddProgramScheduleItem request,
        ProgramSchedule programSchedule,
        CancellationToken cancellationToken)
    {
        int nextIndex = programSchedule.Items.Select(i => i.Index).DefaultIfEmpty(0).Max() + 1;

        ProgramScheduleItem item = BuildItem(programSchedule, nextIndex, request);
        await _programScheduleRepository.AddItem(programSchedule.Id, item, cancellationToken);

        // refresh any playouts that use this schedule
        foreach (Playout playout in programSchedule.Playouts)
        {
            await _channel.WriteAsync(new BuildPlayout(playout.Id, PlayoutBuildMode.Refresh), cancellationToken);
        }

        return ProjectToViewModel(item);
    }

    private Task<Validation<BaseError, ProgramSchedule>> Validate(
        AddProgramScheduleItem request,
        CancellationToken cancellationToken) =>
        ProgramScheduleMustExist(_programScheduleRepository, request.ProgramScheduleId, cancellationToken)
            .BindT(programSchedule => PlayoutModeMustBeValid(request, programSchedule));
}
