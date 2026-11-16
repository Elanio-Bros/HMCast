using System;
using MediatR;

namespace ErsatzTV.Application.Channels;

public record GetChannelTimeline(
    int ChannelId,
    DateTimeOffset From,
    DateTimeOffset To,
    int PageNumber = 1,
    int PageSize = 100,
    bool UseNaiveUnion = false) : IRequest<PagedChannelTimelineViewModel>;
