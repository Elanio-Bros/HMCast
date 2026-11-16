using System.Collections.Generic;

namespace ErsatzTV.Application.Channels;

public record PagedChannelTimelineViewModel(
    int TotalCount,
    List<ChannelTimelineItemViewModel> Items,
    int PageNumber,
    int PageSize)
{
    public IReadOnlyList<ChannelTimelineItemViewModel> Page => Items;
}
