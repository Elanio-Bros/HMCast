using ErsatzTV.Core;
using ErsatzTV.Core.Interfaces.Repositories;
using LanguageExt;
using MediatR;
using System.Threading;
using System.Threading.Tasks;

namespace ErsatzTV.Application.MediaItems;

public class UpdateSingleMediaSkipHandler(IMediaItemRepository mediaItemRepository)
    : IRequestHandler<UpdateSingleMediaSkip, Either<BaseError, Unit>>
{
    public async Task<Either<BaseError, Unit>> Handle(UpdateSingleMediaSkip request, CancellationToken cancellationToken)
    {
        if (request.End <= request.Start)
        {
            return BaseError.New("End time must be greater than start time.");
        }

        return await mediaItemRepository.UpdateSingleMediaSkip(
            request.MediaSkipId,
            request.Start,
            request.End,
            request.Kind,
            cancellationToken);
    }
}
