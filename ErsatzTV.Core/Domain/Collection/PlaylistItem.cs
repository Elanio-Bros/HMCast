namespace ErsatzTV.Core.Domain;

public class PlaylistItem
{
    public int Id { get; set; }
    public int Index { get; set; }
    public int PlaylistId { get; set; }
    public Playlist Playlist { get; set; }
    public CollectionType CollectionType { get; set; }
    public int? CollectionId { get; set; }
    public Collection Collection { get; set; }
    public int? MediaItemId { get; set; }
    public MediaItem MediaItem { get; set; }
    public int? SmartCollectionId { get; set; }
    public SmartCollection SmartCollection { get; set; }
    public PlaybackOrder PlaybackOrder { get; set; }
    public int? Count { get; set; }
    public bool PlayAll { get; set; }
    public bool IncludeInProgramGuide { get; set; }

    // Reprise Nativa
    public bool IsRerun { get; set; }
    public int? RerunWindowDays { get; set; }

    public List<PlaylistItemCommercial> Commercials { get; set; } = new();
}
