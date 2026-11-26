using ErsatzTV.Core.Api.FFmpegProfiles;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using static ErsatzTV.Application.FFmpegProfiles.Mapper;

namespace ErsatzTV.Application.FFmpegProfiles;

public class GetAllFFmpegProfilesForApiHandler(IFFmpegProfileRepository ffmpegProfileRepository)
    : IRequestHandler<GetAllFFmpegProfilesForApi, List<FFmpegFullProfileResponseModel>>
{
    public async Task<List<FFmpegFullProfileResponseModel>> Handle(
        GetAllFFmpegProfilesForApi request,
        CancellationToken cancellationToken)
    {
        List<FFmpegProfile> ffmpegProfiles = await ffmpegProfileRepository.GetAll(cancellationToken);
        return ffmpegProfiles.Map(ProjectToFullResponseModel).ToList();
    }
}
