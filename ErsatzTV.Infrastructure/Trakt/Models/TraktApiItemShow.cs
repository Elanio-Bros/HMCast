namespace ErsatzTV.Infrastructure.Trakt.Models;

public class TraktApiItemShow
{
    public string Title { get; set; }
    public int? Year { get; set; }
    public TraktApiItemIds Ids { get; set; }
}
