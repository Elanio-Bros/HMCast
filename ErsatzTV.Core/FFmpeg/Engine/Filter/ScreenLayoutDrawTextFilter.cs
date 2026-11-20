#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ErsatzTV.Core.FFmpeg.Engine.Environment;

namespace ErsatzTV.Core.FFmpeg.Engine.Filter;

public class ScreenLayoutDrawTextFilter : BaseFilter
{
    private readonly string _textContent;
    private readonly int _x;
    private readonly int _y;
    private readonly int _fontSize;
    private readonly string _fontColor;
    private readonly double _opacity;
    private readonly double? _timeWindowStart;
    private readonly double? _timeWindowEnd;
    private readonly int _fadeInMs;
    private readonly int _fadeOutMs;
    private readonly string? _fontFile;

    public ScreenLayoutDrawTextFilter(
        string textContent,
        int x,
        int y,
        int fontSize = 24,
        string fontColor = "white",
        double opacity = 1.0,
        double? timeWindowStart = null,
        double? timeWindowEnd = null,
        int fadeInMs = 0,
        int fadeOutMs = 0,
        string? fontFile = null)
    {
        _textContent = textContent ?? string.Empty;
        _x = x;
        _y = y;
        _fontSize = fontSize;
        _fontColor = fontColor;
        _opacity = Math.Clamp(opacity, 0.0, 1.0);
        _timeWindowStart = timeWindowStart;
        _timeWindowEnd = timeWindowEnd;
        _fadeInMs = fadeInMs;
        _fadeOutMs = fadeOutMs;
        _fontFile = fontFile;
    }

    public string TextContent => _textContent;
    public int X => _x;
    public int Y => _y;
    public double Opacity => _opacity;
    public string? FontFile => _fontFile;
    public string? FontPath => _fontFile;

    public override string Filter
    {
        get
        {
            string formattedText = FormatText(_textContent);
            string alphaStr = BuildAlphaExpression(_opacity, _fadeInMs, _fadeOutMs, _timeWindowStart, _timeWindowEnd);

            var parts = new List<string>();

            if (!string.IsNullOrWhiteSpace(_fontFile))
            {
                string escapedFont = EscapeFontPath(_fontFile);
                parts.Add($"fontfile='{escapedFont}'");
            }

            parts.Add($"text='{formattedText}'");
            parts.Add($"x={_x}");
            parts.Add($"y={_y}");
            parts.Add($"fontsize={_fontSize}");
            parts.Add($"fontcolor={_fontColor}");
            parts.Add($"alpha={alphaStr}");

            if (_timeWindowStart.HasValue && _timeWindowEnd.HasValue)
            {
                string tStart = _timeWindowStart.Value.ToString("F1", CultureInfo.InvariantCulture);
                string tEnd = _timeWindowEnd.Value.ToString("F1", CultureInfo.InvariantCulture);
                parts.Add($"enable='between(t,{tStart},{tEnd})'");
            }

            return $"drawtext={string.Join(":", parts)}";
        }
    }

    public static string EscapeFontPath(string? fontPath)
    {
        if (string.IsNullOrWhiteSpace(fontPath))
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        for (int i = 0; i < fontPath.Length; i++)
        {
            char c = fontPath[i];
            if (c == '\\')
            {
                // Se a próxima letra for ':', preservamos o escape \:
                if (i + 1 < fontPath.Length && fontPath[i + 1] == ':')
                {
                    sb.Append('\\');
                }
                else
                {
                    sb.Append('/');
                }
            }
            else if (c == ':')
            {
                // Se o caractere anterior não era '\', adicionamos o escape
                if (sb.Length == 0 || sb[sb.Length - 1] != '\\')
                {
                    sb.Append(@"\:");
                }
                else
                {
                    sb.Append(':');
                }
            }
            else if (c == '\'')
            {
                if (sb.Length == 0 || sb[sb.Length - 1] != '\\')
                {
                    sb.Append(@"\'");
                }
                else
                {
                    sb.Append('\'');
                }
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    public static string FormatText(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        string trimmed = input.Trim();
        if (string.Equals(trimmed, "clock", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, "{clock}", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, "{time}", StringComparison.OrdinalIgnoreCase))
        {
            return "%{localtime\\:%H\\\\:%M}";
        }

        string result = input;
        if (result.Contains("{clock}", StringComparison.OrdinalIgnoreCase))
        {
            result = result.Replace("{clock}", "%{localtime\\:%H\\\\:%M}");
        }
        if (result.Contains("{time}", StringComparison.OrdinalIgnoreCase))
        {
            result = result.Replace("{time}", "%{localtime\\:%H\\\\:%M}");
        }

        return EscapeDrawText(result);
    }

    private static string EscapeDrawText(string text)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\'')
            {
                sb.Append(@"\'");
            }
            else if (c == ':')
            {
                if (i > 0 && text[i - 1] == '\\')
                {
                    sb.Append(c);
                }
                else
                {
                    sb.Append(@"\:");
                }
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    private static string BuildAlphaExpression(double opacity, int fadeInMs, int fadeOutMs, double? tStart, double? tEnd)
    {
        string opStr = opacity.ToString("F2", CultureInfo.InvariantCulture);
        if (fadeInMs <= 0 && fadeOutMs <= 0)
        {
            return opStr;
        }

        double inSec = fadeInMs / 1000.0;
        double outSec = fadeOutMs / 1000.0;

        if (inSec > 0 && outSec > 0 && tStart.HasValue && tEnd.HasValue)
        {
            string sStart = tStart.Value.ToString("F1", CultureInfo.InvariantCulture);
            string sIn = (tStart.Value + inSec).ToString("F1", CultureInfo.InvariantCulture);
            string sOut = (tEnd.Value - outSec).ToString("F1", CultureInfo.InvariantCulture);
            string sEnd = tEnd.Value.ToString("F1", CultureInfo.InvariantCulture);
            string dIn = inSec.ToString("F1", CultureInfo.InvariantCulture);
            string dOut = outSec.ToString("F1", CultureInfo.InvariantCulture);

            return $"'if(lt(t,{sIn}), (t-{sStart})/{dIn}*{opStr}, if(gt(t,{sOut}), ({sEnd}-t)/{dOut}*{opStr}, {opStr}))'";
        }

        if (inSec > 0)
        {
            double startVal = tStart ?? 0.0;
            string sStart = startVal.ToString("F1", CultureInfo.InvariantCulture);
            string sIn = (startVal + inSec).ToString("F1", CultureInfo.InvariantCulture);
            string dIn = inSec.ToString("F1", CultureInfo.InvariantCulture);

            return $"'if(lt(t,{sIn}), (t-{sStart})/{dIn}*{opStr}, {opStr})'";
        }

        if (outSec > 0 && tEnd.HasValue)
        {
            string sOut = (tEnd.Value - outSec).ToString("F1", CultureInfo.InvariantCulture);
            string sEnd = tEnd.Value.ToString("F1", CultureInfo.InvariantCulture);
            string dOut = outSec.ToString("F1", CultureInfo.InvariantCulture);

            return $"'if(gt(t,{sOut}), ({sEnd}-t)/{dOut}*{opStr}, {opStr})'";
        }

        return opStr;
    }

    public override FrameState NextState(FrameState currentState) =>
        currentState with { FrameDataLocation = FrameDataLocation.Software };
}
