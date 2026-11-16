using System;
using System.Collections.Generic;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Scheduling;
using LanguageExt;

namespace ErsatzTV.Core.Interfaces.Scheduling;

public interface IChannelScheduleResolver
{
    Option<Playout> ResolveActivePlayout(IEnumerable<Playout> channelPlayouts, DateTimeOffset currentTime);
    ChannelScheduleResult Resolve(IEnumerable<Playout> channelPlayouts, DateTimeOffset currentTime);
    IReadOnlyList<PlayoutWindow> GetEffectiveWindows(Playout playout, IReadOnlyList<Playout> channelPlayouts, DateTimeOffset rangeStart, DateTimeOffset rangeEnd);
}
