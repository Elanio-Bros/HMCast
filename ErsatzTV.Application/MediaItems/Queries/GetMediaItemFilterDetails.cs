using System.Collections.Generic;
using LanguageExt;
using MediatR;

namespace ErsatzTV.Application.MediaItems;

public record MediaItemFilterDetailsViewModel(
    int MediaItemId,
    string Name,
    int? LibraryId,
    string Folder,
    List<int> CollectionIds
);

public record GetMediaItemFilterDetails(int MediaItemId) : IRequest<Option<MediaItemFilterDetailsViewModel>>;
