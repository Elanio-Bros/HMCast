using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using static ErsatzTV.Application.FFmpegProfiles.Mapper;

namespace ErsatzTV.Application.FFmpegProfiles;

public class NewFFmpegProfileHandler(
    IConfigElementRepository configElementRepository,
    IResolutionRepository resolutionRepository)
    : IRequestHandler<NewFFmpegProfile, FFmpegProfileViewModel>
{
    public async Task<FFmpegProfileViewModel> Handle(NewFFmpegProfile request, CancellationToken cancellationToken)
    {
        int defaultResolutionId = await configElementRepository
            .GetValue<int>(ConfigElementKey.FFmpegDefaultResolutionId, cancellationToken)
            .IfNoneAsync(0);

        List<Resolution> allResolutions = await resolutionRepository.GetAll(cancellationToken);

        Option<Resolution> maybeDefaultResolution = allResolutions.Find(r => r.Id == defaultResolutionId);
        Resolution defaultResolution = maybeDefaultResolution.Match(identity, () => allResolutions.Head());

        return ProjectToViewModel(FFmpegProfile.New("New Profile", defaultResolution));
    }
}
