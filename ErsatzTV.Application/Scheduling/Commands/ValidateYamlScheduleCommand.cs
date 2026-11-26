using ErsatzTV.Core.Interfaces.Scheduling;

namespace ErsatzTV.Application.Scheduling;

public record YamlValidationResult(string JsonText, List<string> Messages);

public record ValidateYamlScheduleCommand(string YamlText, bool IsImport) : IRequest<YamlValidationResult>;

public class ValidateYamlScheduleCommandHandler(ISequentialScheduleValidator sequentialScheduleValidator)
    : IRequestHandler<ValidateYamlScheduleCommand, YamlValidationResult>
{
    public async Task<YamlValidationResult> Handle(
        ValidateYamlScheduleCommand request,
        CancellationToken cancellationToken)
    {
        string jsonText = sequentialScheduleValidator.ToJson(request.YamlText);
        IList<string> messages = await sequentialScheduleValidator.GetValidationMessages(request.YamlText, request.IsImport);
        return new YamlValidationResult(jsonText, messages.ToList());
    }
}
