using ErsatzTV.Core.Interfaces.Repositories;
using static ErsatzTV.Application.FFmpegProfiles.Mapper;

namespace ErsatzTV.Application.FFmpegProfiles;

public class GetAllFFmpegProfilesHandler(IFFmpegProfileRepository ffmpegProfileRepository)
    : IRequestHandler<GetAllFFmpegProfiles, List<FFmpegProfileViewModel>>
{
    public Task<List<FFmpegProfileViewModel>> Handle(
        GetAllFFmpegProfiles request,
        CancellationToken cancellationToken) =>
        ffmpegProfileRepository.GetAll(cancellationToken)
            .Map(list => list.Map(ProjectToViewModel).ToList());
}
