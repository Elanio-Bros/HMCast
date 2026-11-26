using ErsatzTV.Core;
using ErsatzTV.Core.Interfaces.Repositories;
using LanguageExt;
using MediatR;
using System.Threading;
using System.Threading.Tasks;

namespace ErsatzTV.Application.MediaItems;

public class CopyMediaSkipsToItemsHandler(IMediaItemRepository mediaItemRepository)
    : IRequestHandler<CopyMediaSkipsToItems, Either<BaseError, Unit>>
{
    public async Task<Either<BaseError, Unit>> Handle(CopyMediaSkipsToItems request, CancellationToken cancellationToken)
    {
        if (request.TargetMediaItemIds == null || request.TargetMediaItemIds.Count == 0)
        {
            return BaseError.New("No target media items selected.");
        }

        return await mediaItemRepository.CopyMediaSkipsToItems(
            request.SourceMediaItemId,
            request.SelectedSkipIds,
            request.TargetMediaItemIds,
            cancellationToken);
    }
}
