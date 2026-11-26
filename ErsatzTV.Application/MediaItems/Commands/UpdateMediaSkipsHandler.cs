using ErsatzTV.Core;
using ErsatzTV.Core.Interfaces.Repositories;
using LanguageExt;
using MediatR;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ErsatzTV.Application.MediaItems;

public class UpdateMediaSkipsHandler(IMediaItemRepository mediaItemRepository)
    : IRequestHandler<UpdateMediaSkips, Either<BaseError, Unit>>
{
    public async Task<Either<BaseError, Unit>> Handle(UpdateMediaSkips request, CancellationToken cancellationToken)
    {
        var skips = (request.Skips ?? []).Select(s => (s.Start, s.End, s.Kind));
        return await mediaItemRepository.UpdateMediaSkips(request.MediaItemId, skips, cancellationToken);
    }
}
