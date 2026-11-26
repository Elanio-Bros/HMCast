using ErsatzTV.Core;
using ErsatzTV.Core.Interfaces.Repositories;
using LanguageExt;
using MediatR;

namespace ErsatzTV.Application.MediaItems;

public class UpdateMediaItemBasicMetadataHandler(IMediaItemRepository mediaItemRepository)
    : IRequestHandler<UpdateMediaItemBasicMetadata, Either<BaseError, Unit>>
{
    public Task<Either<BaseError, Unit>> Handle(UpdateMediaItemBasicMetadata request, CancellationToken cancellationToken) =>
        mediaItemRepository.UpdateBasicMetadata(
            request.MediaItemId,
            request.Title,
            request.SortTitle,
            request.OriginalTitle,
            request.Year,
            request.ContentRating,
            request.Plot,
            cancellationToken);
}
