using ErsatzTV.Core.Domain;

namespace ErsatzTV.Core.Trakt;

public record TraktItemWithGuids(
    int TraktId,
    int Rank,
    string DisplayTitle,
    string Title,
    int? Year,
    int Season,
    int Episode,
    TraktItemKind Kind,
    List<string> Guids);
