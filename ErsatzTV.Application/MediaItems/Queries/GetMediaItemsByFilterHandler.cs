using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core.Comparison;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using MediatR;

namespace ErsatzTV.Application.MediaItems;

public class GetMediaItemsByFilterHandler : IRequestHandler<GetMediaItemsByFilter, List<NamedMediaItemViewModel>>
{
    private readonly IMediaCollectionRepository _mediaCollectionRepository;

    public GetMediaItemsByFilterHandler(IMediaCollectionRepository mediaCollectionRepository)
    {
        _mediaCollectionRepository = mediaCollectionRepository;
    }

    public async Task<List<NamedMediaItemViewModel>> Handle(
        GetMediaItemsByFilter request,
        CancellationToken cancellationToken)
    {
        List<MediaItem> items = request.FilterKind switch
        {
            MediaItemFilterKind.Library when request.LibraryId.HasValue =>
                await _mediaCollectionRepository.GetItemsFromLibrary(request.LibraryId.Value),

            MediaItemFilterKind.Folder when request.LibraryId.HasValue =>
                await _mediaCollectionRepository.GetItemsFromFolder(request.LibraryId.Value, request.Folder ?? string.Empty),

            MediaItemFilterKind.Collection when request.CollectionId.HasValue =>
                await _mediaCollectionRepository.GetItems(request.CollectionId.Value),

            _ => new List<MediaItem>()
        };

        return items
            .Select(Mapper.ProjectToViewModel)
            .OrderBy(vm => vm.Name, NaturalStringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
