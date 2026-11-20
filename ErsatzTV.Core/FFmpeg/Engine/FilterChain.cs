#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine;

public record FilterChain(
    List<IPipelineFilterStep> VideoFilterSteps,
    List<IPipelineFilterStep> SubtitleFilterSteps,
    List<IPipelineFilterStep> GraphicsEngineFilterSteps,
    List<IPipelineFilterStep> SubtitleOverlayFilterSteps,
    List<IPipelineFilterStep> GraphicsEngineOverlayFilterSteps,
    List<IPipelineFilterStep> PixelFormatFilterSteps)
{
    public static readonly FilterChain Empty = new([], [], [], [], [], []);
}
