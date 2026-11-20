#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using ErsatzTV.Core.FFmpeg.Engine.Environment;

namespace ErsatzTV.Core.FFmpeg.Engine.Filter;

public class ScreenLayoutOverlayFilter : BaseFilter
{
    private readonly int _x;
    private readonly int _y;
    private readonly double _opacity;
    private readonly double? _timeWindowStart;
    private readonly double? _timeWindowEnd;
    private readonly int _fadeInMs;
    private readonly int _fadeOutMs;
    private readonly bool _isVideoLoop;

    public ScreenLayoutOverlayFilter(
        int x,
        int y,
        double opacity = 1.0,
        double? timeWindowStart = null,
        double? timeWindowEnd = null,
        int fadeInMs = 0,
        int fadeOutMs = 0,
        bool isVideoLoop = false)
    {
        _x = x;
        _y = y;
        _opacity = Math.Clamp(opacity, 0.0, 1.0);
        _timeWindowStart = timeWindowStart;
        _timeWindowEnd = timeWindowEnd;
        _fadeInMs = fadeInMs;
        _fadeOutMs = fadeOutMs;
        _isVideoLoop = isVideoLoop;
    }

    public int X => _x;
    public int Y => _y;
    public double Opacity => _opacity;
    public bool IsVideoLoop => _isVideoLoop;

    public override string Filter
    {
        get
        {
            var parts = new List<string>
            {
                $"x={_x}",
                $"y={_y}"
            };

            if (_isVideoLoop)
            {
                parts.Add("eof_action=repeat");
                parts.Add("shortest=0");
            }

            if (_timeWindowStart.HasValue && _timeWindowEnd.HasValue)
            {
                string tStart = _timeWindowStart.Value.ToString("F1", CultureInfo.InvariantCulture);
                string tEnd = _timeWindowEnd.Value.ToString("F1", CultureInfo.InvariantCulture);
                parts.Add($"enable='between(t,{tStart},{tEnd})'");
            }

            return $"overlay={string.Join(":", parts)}";
        }
    }

    public override FrameState NextState(FrameState currentState) =>
        currentState with { FrameDataLocation = FrameDataLocation.Software };
}
