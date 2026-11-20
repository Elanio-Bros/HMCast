#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine;

public record FFmpegPipeline(IList<IPipelineStep> PipelineSteps, bool IsIntelVaapiOrQsv);
