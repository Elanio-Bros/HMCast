using System;
using System.Collections.Generic;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Scheduling;
using LanguageExt;

namespace ErsatzTV.Core.Interfaces.Scheduling;

public interface IPlayoutCalendarEvaluator
{
    bool IsPlayoutActive(Playout playout, DateTimeOffset currentTime);
    PlayoutRuntimeStatus GetPlayoutStatus(Playout playout, DateTimeOffset currentTime);
    Option<Playout> SelectActivePlayout(IEnumerable<Playout> channelPlayouts, DateTimeOffset currentTime);
    IReadOnlyList<PlayoutWindow> GetActiveWindows(Playout playout, DateTimeOffset rangeStart, DateTimeOffset rangeEnd);
    IReadOnlyList<PlayoutWindow> GetEffectiveWindows(Playout playout, IReadOnlyList<Playout> channelPlayouts, DateTimeOffset rangeStart, DateTimeOffset rangeEnd);
}
