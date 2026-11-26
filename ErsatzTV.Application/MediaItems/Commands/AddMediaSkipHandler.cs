using ErsatzTV.Core;
using ErsatzTV.Core.Errors;
using ErsatzTV.Core.Interfaces.Repositories;
using LanguageExt;
using MediatR;
using System.Threading;
using System.Threading.Tasks;

namespace ErsatzTV.Application.MediaItems;

public class AddMediaSkipHandler(IMediaItemRepository mediaItemRepository)
    : IRequestHandler<AddMediaSkip, Either<BaseError, Unit>>
{
    public async Task<Either<BaseError, Unit>> Handle(AddMediaSkip request, CancellationToken cancellationToken)
    {
        if (request.End <= request.Start)
        {
            return BaseError.New("End time must be greater than start time.");
        }

        return await mediaItemRepository.AddMediaSkip(
            request.MediaItemId,
            request.Start,
            request.End,
            request.Kind,
            request.Source,
            cancellationToken);
    }
}
