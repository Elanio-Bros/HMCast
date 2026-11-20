#nullable enable
using ErsatzTV.Core.FFmpeg.Engine.Environment;

namespace ErsatzTV.Core.FFmpeg.Engine.Filter;

public class ScreenLayoutRawFilter : BaseFilter
{
    private readonly string _filter;

    public ScreenLayoutRawFilter(string filter)
    {
        _filter = filter;
    }

    public override string Filter => _filter;

    public override FrameState NextState(FrameState currentState) =>
        currentState with { FrameDataLocation = FrameDataLocation.Software };
}
