using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using MediatR;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ErsatzTV.Application.MediaItems;

public class GetMediaItemSkipsHandler(IMediaItemRepository mediaItemRepository)
    : IRequestHandler<GetMediaItemSkips, List<MediaSkip>>
{
    public async Task<List<MediaSkip>> Handle(GetMediaItemSkips request, CancellationToken cancellationToken)
    {
        List<MediaSkip> skips = await mediaItemRepository.GetMediaSkips(request.MediaItemId, cancellationToken);
        return skips.OrderBy(ms => ms.Start).ToList();
    }
}
