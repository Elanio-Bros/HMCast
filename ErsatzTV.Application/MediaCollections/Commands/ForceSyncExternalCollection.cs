using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using MediatR;

namespace ErsatzTV.Application.MediaCollections;

public record ForceSyncExternalCollection(int ExternalCollectionId)
    : IRequest<Either<BaseError, ExternalCollection>>;
