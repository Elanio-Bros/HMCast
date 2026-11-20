using ErsatzTV.Core.FFmpeg;
using ErsatzTV.Core.FFmpeg.Engine;

namespace ErsatzTV.Core.Interfaces.FFmpeg;

public interface ITempFilePool
{
    string GetNextTempFile(TempFileCategory category);
}
