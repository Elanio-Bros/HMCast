using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.Resolutions;

public class CreateCustomResolutionHandler(IResolutionRepository resolutionRepository)
    : IRequestHandler<CreateCustomResolution, Option<BaseError>>
{
    public async Task<Option<BaseError>> Handle(CreateCustomResolution request, CancellationToken cancellationToken)
    {
        Validation<BaseError, Resolution> validation = await Validate(request, cancellationToken);
        return await validation.Match(
            r => resolutionRepository.Create(r, cancellationToken),
            error => Task.FromResult<Option<BaseError>>(error.Join()));
    }

    private Task<Validation<BaseError, Resolution>> Validate(
        CreateCustomResolution request,
        CancellationToken cancellationToken) =>
        ResolutionMustBeUnique(request, cancellationToken)
            .MapT(_ => new Resolution
            {
                Name = $"{request.Width}x{request.Height}",
                Width = request.Width,
                Height = request.Height,
                IsCustom = true
            });

    private async Task<Validation<BaseError, Unit>> ResolutionMustBeUnique(
        CreateCustomResolution request,
        CancellationToken cancellationToken)
    {
        if (await resolutionRepository.Exists(request.Width, request.Height, cancellationToken))
        {
            return BaseError.New("Resolution width and height must be unique");
        }

        if (request.Height <= 0 || request.Width <= 0)
        {
            return BaseError.New("Resolution width or height is invalid");
        }

        return Unit.Default;
    }
}
