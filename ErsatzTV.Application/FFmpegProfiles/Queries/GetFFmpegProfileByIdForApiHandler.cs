using ErsatzTV.Core.Api.FFmpegProfiles;
using ErsatzTV.Core.Interfaces.Repositories;
using static ErsatzTV.Application.FFmpegProfiles.Mapper;

namespace ErsatzTV.Application.FFmpegProfiles;

public class
    GetFFmpegProfileByIdForApiHandler : IRequestHandler<GetFFmpegFullProfileByIdForApi,
    Option<FFmpegFullProfileResponseModel>>
{
    private readonly IFFmpegProfileRepository _ffmpegProfileRepository;

    public GetFFmpegProfileByIdForApiHandler(IFFmpegProfileRepository ffmpegProfileRepository) =>
        _ffmpegProfileRepository = ffmpegProfileRepository;

    public Task<Option<FFmpegFullProfileResponseModel>> Handle(
        GetFFmpegFullProfileByIdForApi request,
        CancellationToken cancellationToken) =>
        _ffmpegProfileRepository.GetById(request.Id, cancellationToken)
            .MapT(ProjectToFullResponseModel);
}
