namespace ErsatzTV.Core.Trakt;

public record TraktCollectionInfo(
    string User,
    string List,
    string Name,
    string Description,
    int ItemCount,
    int TraktId);
