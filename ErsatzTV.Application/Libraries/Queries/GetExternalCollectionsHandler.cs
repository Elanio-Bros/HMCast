using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.Libraries;

public class GetExternalCollectionsHandler(ILibraryRepository libraryRepository)
    : IRequestHandler<GetExternalCollections, List<LibraryViewModel>>
{
    public async Task<List<LibraryViewModel>> Handle(
        GetExternalCollections request,
        CancellationToken cancellationToken)
    {
        List<LibraryViewModel> result = new();

        (List<int> embyIds, List<int> jellyfinIds, List<int> plexIds) =
            await libraryRepository.GetExternalCollectionSourceIds(cancellationToken);

        result.AddRange(embyIds.Map(id => new LibraryViewModel("Emby", 0, "Collections", 0, id, string.Empty)));
        result.AddRange(jellyfinIds.Map(id => new LibraryViewModel("Jellyfin", 0, "Collections", 0, id, string.Empty)));
        result.AddRange(plexIds.Map(id => new LibraryViewModel("Plex", 0, "Collections", 0, id, string.Empty)));

        return result;
    }
}
