using ErsatzTV.Core;
using ErsatzTV.Core.Interfaces.Repositories;
using LanguageExt;
using MediatR;

namespace ErsatzTV.Application.MediaItems;

public class BulkUpdateMediaSkipsHandler(IMediaItemRepository mediaItemRepository)
    : IRequestHandler<BulkUpdateMediaSkips, Either<BaseError, Unit>>
{
    public async Task<Either<BaseError, Unit>> Handle(BulkUpdateMediaSkips request, CancellationToken cancellationToken)
    {
        if (request.MediaItemIds == null || request.MediaItemIds.Count == 0)
        {
            return BaseError.New("At least one Media Item ID must be provided.");
        }
        
        if (request.IntroDuration.HasValue && request.IntroDuration.Value < TimeSpan.Zero)
        {
            return BaseError.New("IntroDuration must be greater than or equal to zero.");
        }

        if (request.FinishDuration.HasValue && request.FinishDuration.Value < TimeSpan.Zero)
        {
            return BaseError.New("FinishDuration must be greater than or equal to zero.");
        }

        await mediaItemRepository.BulkUpdateMediaSkips(
            request.MediaItemIds,
            request.IntroDuration,
            request.FinishDuration,
            cancellationToken);

        return Unit.Default;
    }
}
