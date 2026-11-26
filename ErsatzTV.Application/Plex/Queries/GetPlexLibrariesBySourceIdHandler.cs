using ErsatzTV.Core.Interfaces.Repositories;
using static ErsatzTV.Application.Plex.Mapper;

namespace ErsatzTV.Application.Plex;

public class GetPlexLibrariesBySourceIdHandler(IMediaSourceRepository mediaSourceRepository)
    : IRequestHandler<GetPlexLibrariesBySourceId, List<PlexLibraryViewModel>>
{
    public async Task<List<PlexLibraryViewModel>> Handle(
        GetPlexLibrariesBySourceId request,
        CancellationToken cancellationToken)
    {
        return await mediaSourceRepository
            .GetPlexLibraries(request.PlexMediaSourceId, cancellationToken)
            .Map(list => list.Map(ProjectToViewModel).ToList());
    }
}
