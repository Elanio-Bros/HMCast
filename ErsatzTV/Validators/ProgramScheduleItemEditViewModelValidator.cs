using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Scheduling;
using ErsatzTV.ViewModels;
using FluentValidation;

namespace ErsatzTV.Validators;

public class ProgramScheduleItemEditViewModelValidator : AbstractValidator<ProgramScheduleItemEditViewModel>
{
    public ProgramScheduleItemEditViewModelValidator()
    {
        When(
            i => i.StartType == StartType.Fixed,
            () => RuleFor(i => i.StartTime).NotNull());

        When(
            i => i.DurationMode == ScheduleItemDurationMode.FixedTimeBlock,
            () => RuleFor(i => i.TargetDuration).NotNull());
    }
}
