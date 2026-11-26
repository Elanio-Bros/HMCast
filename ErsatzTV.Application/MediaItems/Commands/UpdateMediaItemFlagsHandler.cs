using ErsatzTV.Core;
using ErsatzTV.Core.Interfaces.Repositories;
using LanguageExt;
using MediatR;

namespace ErsatzTV.Application.MediaItems;

public class UpdateMediaItemFlagsHandler(IMediaItemRepository mediaItemRepository)
    : IRequestHandler<UpdateMediaItemFlags, Either<BaseError, Unit>>
{
    public async Task<Either<BaseError, Unit>> Handle(UpdateMediaItemFlags request, CancellationToken cancellationToken)
    {
        await mediaItemRepository.UpdateFlags(
            request.MediaItemIds,
            request.ShowIntro,
            request.ShowFinish,
            request.ShowPreview,
            request.ShowRecap,
            request.ShowCut,
            cancellationToken);

        return Unit.Default;
    }
}
