using ErsatzTV.Core;
using ErsatzTV.Core.Interfaces.Repositories;
using LanguageExt;
using MediatR;
using System.Threading;
using System.Threading.Tasks;

namespace ErsatzTV.Application.MediaItems;

public class RemoveMediaSkipsHandler(IMediaItemRepository mediaItemRepository)
    : IRequestHandler<RemoveMediaSkips, Either<BaseError, Unit>>
{
    public async Task<Either<BaseError, Unit>> Handle(RemoveMediaSkips request, CancellationToken cancellationToken)
    {
        if (request.MediaSkipIds == null || request.MediaSkipIds.Count == 0)
        {
            return Unit.Default;
        }

        await mediaItemRepository.RemoveMediaSkips(request.MediaSkipIds, cancellationToken);
        return Unit.Default;
    }
}
