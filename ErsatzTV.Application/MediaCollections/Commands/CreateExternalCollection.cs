using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using MediatR;

namespace ErsatzTV.Application.MediaCollections;

public record CreateExternalCollection(
    string Name,
    ExternalCollectionProvider Provider,
    string Url,
    string ExternalId = null,
    int SyncFrequencyHours = 24,
    bool AutoSync = true,
    string Description = null) : IRequest<Either<BaseError, ExternalCollectionViewModel>>;
