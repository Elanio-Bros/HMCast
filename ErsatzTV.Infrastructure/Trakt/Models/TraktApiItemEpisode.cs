namespace ErsatzTV.Infrastructure.Trakt.Models;

public class TraktApiItemEpisode
{
    public int Season { get; set; }
    public int Number { get; set; }
    public string Title { get; set; }
    public TraktApiItemIds Ids { get; set; }
}
