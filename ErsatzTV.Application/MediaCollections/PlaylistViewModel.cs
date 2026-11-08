namespace ErsatzTV.Application.MediaCollections;

public record PlaylistViewModel(int Id, string Name, bool IsSystem, int ItemCount = 0);
