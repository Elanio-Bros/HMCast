namespace ErsatzTV.Infrastructure.Trakt.Models;

public class TraktApiItemResponse
{
    public int Rank { get; set; }
    public int Id { get; set; }
    public string Type { get; set; }
    public TraktApiItemMovie Movie { get; set; }
    public TraktApiItemShow Show { get; set; }
    public TraktApiItemSeason Season { get; set; }
    public TraktApiItemEpisode Episode { get; set; }
}
