using ErsatzTV.Core;
using LanguageExt;
using MediatR;

namespace ErsatzTV.Application.Playouts;

public record UpdatePlayoutEnabledStatus(int PlayoutId, bool IsEnabled)
    : IRequest<Either<BaseError, Unit>>;
