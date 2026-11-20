#nullable enable
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace ErsatzTV.Core.FFmpeg.Engine.Runtime;

public interface IRuntimeInfo
{
    [SuppressMessage("ReSharper", "InconsistentNaming")]
    bool IsOSPlatform(OSPlatform osPlatform);
}
