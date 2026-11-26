using ErsatzTV.Core.Interfaces.Repositories;
using static ErsatzTV.Application.FFmpegProfiles.Mapper;

namespace ErsatzTV.Application.FFmpegProfiles;

public class GetFFmpegProfileByIdHandler(IFFmpegProfileRepository ffmpegProfileRepository)
    : IRequestHandler<GetFFmpegProfileById, Option<FFmpegProfileViewModel>>
{
    public Task<Option<FFmpegProfileViewModel>> Handle(
        GetFFmpegProfileById request,
        CancellationToken cancellationToken) =>
        ffmpegProfileRepository.GetById(request.Id, cancellationToken)
            .MapT(ProjectToViewModel);
}
