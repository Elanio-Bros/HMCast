using Newtonsoft.Json;

namespace ErsatzTV.Infrastructure.Trakt.Models;

public class TraktApiListResponse
{
    public string Name { get; set; }
    public string Description { get; set; }

    [JsonProperty("item_count")]
    public int ItemCount { get; set; }

    public TraktApiListIds Ids { get; set; }
    public TraktUser User { get; set; }
}
