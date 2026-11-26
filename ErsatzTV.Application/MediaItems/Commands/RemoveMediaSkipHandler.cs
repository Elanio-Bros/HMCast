using ErsatzTV.Core;
using ErsatzTV.Core.Interfaces.Repositories;
using LanguageExt;
using MediatR;
using System.Threading;
using System.Threading.Tasks;

namespace ErsatzTV.Application.MediaItems;

public class RemoveMediaSkipHandler(IMediaItemRepository mediaItemRepository)
    : IRequestHandler<RemoveMediaSkip, Either<BaseError, Unit>>
{
    public async Task<Either<BaseError, Unit>> Handle(RemoveMediaSkip request, CancellationToken cancellationToken)
    {
        await mediaItemRepository.RemoveMediaSkip(request.MediaSkipId, cancellationToken);
        return Unit.Default;
    }
}
