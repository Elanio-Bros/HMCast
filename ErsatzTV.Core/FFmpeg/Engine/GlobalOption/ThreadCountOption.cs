#nullable enable
using System.Globalization;

namespace ErsatzTV.Core.FFmpeg.Engine.GlobalOption;

public class ThreadCountOption : GlobalOption
{
    private readonly int _threadCount;

    public ThreadCountOption(int threadCount) => _threadCount = threadCount;

    public override string[] GlobalOptions => new[]
        { "-threads", _threadCount.ToString(CultureInfo.InvariantCulture) };
}
