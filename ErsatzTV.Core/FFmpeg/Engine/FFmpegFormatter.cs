#nullable enable
using System.Globalization;

namespace ErsatzTV.Core.FFmpeg.Engine;

public static class FFmpegFormatter
{
    public static string Milliseconds(TimeSpan timeSpan) =>
        ((long)timeSpan.TotalMilliseconds).ToString(CultureInfo.InvariantCulture) + "ms";
}
