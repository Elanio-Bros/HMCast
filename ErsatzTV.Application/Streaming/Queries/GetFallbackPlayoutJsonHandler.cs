using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Scheduling;
using ErsatzTV.Core.Interfaces.Streaming;
using MediatR;

namespace ErsatzTV.Application.Streaming;

public class GetFallbackPlayoutJsonHandler(
    IFallbackPlayoutService fallbackPlayoutService,
    IPlayoutItemConverter playoutItemConverter)
    : IRequestHandler<GetFallbackPlayoutJson, Option<Core.Next.PlayoutItem>>
{
    public async Task<Option<Core.Next.PlayoutItem>> Handle(
        GetFallbackPlayoutJson request,
        CancellationToken cancellationToken)
    {
        Either<BaseError, PlayoutItemWithPath> maybePlayoutItem =
            await fallbackPlayoutService.CheckForFallback(request.ChannelNumber, request.Now, cancellationToken);

        foreach (PlayoutItemWithPath itemWithPath in maybePlayoutItem.RightToSeq())
        {
            return await playoutItemConverter.ToNext(
                request.ChannelNumber,
                itemWithPath.PlayoutItem,
                cancellationToken);
        }

        return None;
    }
}
