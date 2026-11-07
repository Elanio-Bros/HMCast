using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using MediatR;

namespace ErsatzTV.Application.MediaCollections;

public record ForceSyncAllExternalCollections()
    : IRequest<Either<BaseError, List<ExternalCollection>>>;
