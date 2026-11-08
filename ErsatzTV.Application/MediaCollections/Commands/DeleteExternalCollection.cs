using ErsatzTV.Core;
using MediatR;

namespace ErsatzTV.Application.MediaCollections;

public record DeleteExternalCollection(int ExternalCollectionId) : IRequest<Either<BaseError, Unit>>;
