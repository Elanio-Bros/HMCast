#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine.Pipeline;

public record PipelineContext(
    HardwareAccelerationMode HardwareAccelerationMode,
    bool HasGraphicsEngine,
    bool HasSubtitleOverlay,
    bool HasSubtitleText,
    bool ShouldDeinterlace,
    bool Is10BitOutput,
    bool IsIntelVaapiOrQsv,
    bool IsHdr,
    bool HasNoVideo = false);
