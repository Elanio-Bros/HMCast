using System.Collections.Generic;
using MediatR;

namespace ErsatzTV.Application.MediaItems;

public enum MediaItemFilterKind
{
    Library = 0,
    Folder = 1,
    Collection = 2
}

public record GetMediaItemsByFilter(
    MediaItemFilterKind FilterKind,
    int? LibraryId = null,
    string Folder = null,
    int? CollectionId = null
) : IRequest<List<NamedMediaItemViewModel>>;
