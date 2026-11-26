using MediatR;

namespace ErsatzTV.Application.Streaming;

public sealed record GetFallbackPlayoutJson(string ChannelNumber, DateTimeOffset Now)
    : IRequest<Option<Core.Next.PlayoutItem>>;
