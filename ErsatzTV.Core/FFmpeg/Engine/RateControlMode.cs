#nullable enable
using System.Diagnostics.CodeAnalysis;

namespace ErsatzTV.Core.FFmpeg.Engine;

[SuppressMessage("ReSharper", "InconsistentNaming")]
public enum RateControlMode
{
    CBR,
    CQP,
    VBR
}
