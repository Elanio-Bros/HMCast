using ErsatzTV.Application.Commercials;
using ErsatzTV.Application.MediaItems;
using ErsatzTV.Core.Domain;

namespace ErsatzTV.Application.MediaCollections;

public record PlaylistItemViewModel(
    int Id,
    int Index,
    CollectionType CollectionType,
    MediaCollectionViewModel Collection,
    SmartCollectionViewModel SmartCollection,
    NamedMediaItemViewModel MediaItem,
    PlaybackOrder PlaybackOrder,
    int? Count,
    bool PlayAll,
    bool IncludeInProgramGuide,
    bool IsRerun = false,
    int? RerunWindowDays = null)
{
    public List<ItemCommercialViewModel> Commercials { get; init; } = new();
}
