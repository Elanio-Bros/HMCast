using System;
using System.Text.Json.Serialization;
using ErsatzTV.Core.Domain.Filler;
using LanguageExt;

namespace ErsatzTV.Application.Channels;

public record ChannelTimelineItemViewModel(
    int? PlayoutId,
    string PlayoutName,
    string PlayoutSourceTitle,
    string Title,
    DateTimeOffset Start,
    DateTimeOffset Finish,
    string Duration,
    string CustomTitle,
    bool IsGap = false,
    [property: JsonIgnore] Option<FillerKind> FillerKind = default,
    string SchedulingContext = "",
    bool IsScheduleNotGenerated = false,
    bool IsPeriodEnd = false)
{
    public TimeSpan DurationTimeSpan => Finish - Start;
}
