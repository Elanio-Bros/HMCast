#nullable enable
using System.Globalization;

namespace ErsatzTV.Core.FFmpeg.Engine;

public static class AspectRatio
{
    public static string CalculateSAR(int width, int height, string displayAspectRatio)
    {
        if (string.IsNullOrWhiteSpace(displayAspectRatio) || width <= 0 || height <= 0)
        {
            return "1:1";
        }

        // first check for decimal DAR
        if (!double.TryParse(displayAspectRatio, NumberStyles.Any, CultureInfo.InvariantCulture, out double dar))
        {
            // if not, assume it's a ratio
            string[] split = displayAspectRatio.Split(':');
            if (split.Length < 2 ||
                !double.TryParse(split[0], NumberStyles.Any, CultureInfo.InvariantCulture, out double num) ||
                !double.TryParse(split[1], NumberStyles.Any, CultureInfo.InvariantCulture, out double den) ||
                den == 0)
            {
                return "1:1";
            }

            dar = num / den;
        }

        double res = width / (double)height;
        var formattedDar = string.Format(
            CultureInfo.InvariantCulture,
            dar % 1 == 0 ? "{0:F0}" : "{0:0.############}",
            dar);
        var formattedRes = string.Format(
            CultureInfo.InvariantCulture,
            res % 1 == 0 ? "{0:F0}" : "{0:0.############}",
            res);
        return $"{formattedDar}:{formattedRes}";
    }
}
