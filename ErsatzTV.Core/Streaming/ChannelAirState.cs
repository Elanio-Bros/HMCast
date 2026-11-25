namespace ErsatzTV.Core.Streaming;

public record ChannelAirState
{
    public int? PlayoutId { get; init; }
    public int? MediaItemId { get; init; }
    public string MediaPath { get; init; }
    public DateTimeOffset Start { get; init; }
    public DateTimeOffset Finish { get; init; }
    public bool IsFallback { get; init; }

    public static ChannelAirState Fallback() => new()
    {
        IsFallback = true,
        PlayoutId = null,
        MediaItemId = null,
        MediaPath = null
    };

    public static bool HasAirChanged(ChannelAirState current, ChannelAirState expected)
    {
        if (current == null && expected == null)
        {
            return false;
        }

        if (current == null || expected == null)
        {
            return true;
        }

        if (current.IsFallback != expected.IsFallback)
        {
            return true;
        }

        if (current.IsFallback && expected.IsFallback)
        {
            return false;
        }

        if (current.PlayoutId != expected.PlayoutId)
        {
            return true;
        }

        if (current.MediaItemId != expected.MediaItemId)
        {
            return true;
        }

        if (!string.IsNullOrEmpty(current.MediaPath) &&
            !string.IsNullOrEmpty(expected.MediaPath) &&
            !string.Equals(current.MediaPath, expected.MediaPath, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Se o Start foi alterado significativamente (ex: reset / recomeçar do início / corte no início)
        if (Math.Abs((current.Start - expected.Start).TotalSeconds) > 1.0)
        {
            return true;
        }

        // Se o Finish mudou significativamente
        if (Math.Abs((current.Finish - expected.Finish).TotalSeconds) > 1.0)
        {
            return true;
        }

        return false;
    }
}
