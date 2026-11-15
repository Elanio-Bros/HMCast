using System;

namespace ErsatzTV.Core.Scheduling;

public readonly record struct PlayoutWindow(DateTimeOffset Start, DateTimeOffset End)
{
    public bool Contains(DateTimeOffset time) => time >= Start && time < End;

    public TimeSpan Duration => End - Start;

    public override string ToString() => $"[{Start:yyyy-MM-dd HH:mm:ss zzz}, {End:yyyy-MM-dd HH:mm:ss zzz})";
}
