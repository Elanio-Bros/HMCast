using ErsatzTV.Core.Domain;

namespace ErsatzTV.Application.MediaCollections;

public record ReplacePlaylistItem(
    int Index,
    CollectionType CollectionType,
    int? CollectionId,
    int? SmartCollectionId,
    int? MediaItemId,
    PlaybackOrder PlaybackOrder,
    int? Count,
    bool PlayAll,
    bool IncludeInProgramGuide,
    bool IsRerun = false,
    int? RerunWindowDays = null,
    List<ReplacePlaylistItemCommercial> Commercials = null);

public record ReplacePlaylistItemCommercial(
    int CommercialPresetId,
    CommercialBreakPlacement Placement);
