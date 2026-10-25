using YamlDotNet.Serialization;

namespace ErsatzTV.Core.Scheduling.YamlScheduling.Models;

public class YamlPlayoutContentPlaylistItem : YamlPlayoutContentItem
{
    public string Playlist { get; set; }

    public override string Order
    {
        get => "none";
        set => throw new NotSupportedException();
    }
}
