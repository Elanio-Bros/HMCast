using System;
using ErsatzTV.Core.Domain;

namespace ErsatzTV.Core.Streaming;

public record PreCachedChannelSession(
    string ChannelNumber,
    int ChannelId,
    int PlayoutId,
    PlayoutItem CurrentItem,
    PlayoutItem NextItem,
    string MediaFilePath,
    TimeSpan CurrentSeek,
    DateTimeOffset PreparedAt,
    DateTimeOffset ItemStart,
    DateTimeOffset ItemFinish,
    DateTimeOffset Until)
{
    public PreCachedChannelSession(
        string ChannelNumber,
        int ChannelId,
        PlayoutItem CurrentItem,
        PlayoutItem NextItem,
        string MediaFilePath,
        TimeSpan CurrentSeek,
        DateTimeOffset PreparedAt,
        DateTimeOffset ItemFinish)
        : this(
            ChannelNumber,
            ChannelId,
            CurrentItem?.PlayoutId ?? 0,
            CurrentItem,
            NextItem,
            MediaFilePath,
            CurrentSeek,
            PreparedAt,
            CurrentItem != null ? new DateTimeOffset(DateTime.SpecifyKind(CurrentItem.Start, DateTimeKind.Utc)) : PreparedAt,
            ItemFinish,
            ItemFinish)
    {
    }

    public bool IsValidFor(DateTimeOffset now, int? expectedPlayoutId = null) =>
        (expectedPlayoutId == null || PlayoutId == expectedPlayoutId.Value) &&
        now.ToUniversalTime() >= ItemStart.ToUniversalTime() &&
        now.ToUniversalTime() < Until.ToUniversalTime();
}
