using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Search;

namespace ErsatzTV.Application.FFmpegProfiles;

public class DeleteFFmpegProfileHandler(
    IFFmpegProfileRepository ffmpegProfileRepository,
    IChannelRepository channelRepository,
    IConfigElementRepository configElementRepository,
    ISearchTargets searchTargets)
    : IRequestHandler<DeleteFFmpegProfile, Either<BaseError, Unit>>
{
    public async Task<Either<BaseError, Unit>> Handle(
        DeleteFFmpegProfile request,
        CancellationToken cancellationToken)
    {
        Validation<BaseError, FFmpegProfile> validation = await Validate(request, cancellationToken);
        return await validation.Apply(p => DoDeletion(p, cancellationToken));
    }

    private async Task<Unit> DoDeletion(FFmpegProfile ffmpegProfile, CancellationToken cancellationToken)
    {
        await ffmpegProfileRepository.Delete(ffmpegProfile.Id, cancellationToken);
        searchTargets.SearchTargetsChanged();
        return Unit.Default;
    }

    private async Task<Validation<BaseError, FFmpegProfile>> Validate(
        DeleteFFmpegProfile request,
        CancellationToken cancellationToken) =>
        (await FFmpegProfileMustNotBeUsed(request, cancellationToken),
            await FFmpegProfileMustNotBeDefault(request, cancellationToken),
            await FFmpegProfileMustExist(request, cancellationToken))
        .Apply((_, _, ffmpegProfile) => ffmpegProfile);

    private Task<Validation<BaseError, FFmpegProfile>> FFmpegProfileMustExist(
        DeleteFFmpegProfile request,
        CancellationToken cancellationToken) =>
        ffmpegProfileRepository.GetById(request.FFmpegProfileId, cancellationToken)
            .Map(o => o.ToValidation(BaseError.NotFound($"FFmpegProfile {request.FFmpegProfileId} does not exist")));

    private async Task<Validation<BaseError, Unit>> FFmpegProfileMustNotBeUsed(
        DeleteFFmpegProfile request,
        CancellationToken cancellationToken)
    {
        int count = await channelRepository.CountByFFmpegProfileId(request.FFmpegProfileId, cancellationToken);

        if (count > 0)
        {
            return BaseError.Conflict(
                $"Cannot delete FFmpeg Profile that is used by {count} {(count > 1 ? "channels" : "channel")}");
        }

        return Unit.Default;
    }

    private async Task<Validation<BaseError, Unit>> FFmpegProfileMustNotBeDefault(
        DeleteFFmpegProfile request,
        CancellationToken cancellationToken)
    {
        Option<int> defaultFFmpegProfileId =
            await configElementRepository.GetValue<int>(ConfigElementKey.FFmpegDefaultProfileId, cancellationToken);

        if (defaultFFmpegProfileId.Any(id => id == request.FFmpegProfileId))
        {
            return BaseError.BadRequest("Cannot delete default FFmpeg Profile");
        }

        return Unit.Default;
    }
}
