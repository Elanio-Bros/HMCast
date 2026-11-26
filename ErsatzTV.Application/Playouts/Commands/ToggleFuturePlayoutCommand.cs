using ErsatzTV.Core;
using MediatR;

namespace ErsatzTV.Application.Playouts;

public sealed record ToggleFuturePlayoutResponse(int PlayoutId, bool IsEnabled);

public sealed record ToggleFuturePlayoutCommand(string ChannelNumber, bool Enabled = true)
    : IRequest<Option<Either<BaseError, ToggleFuturePlayoutResponse>>>;
