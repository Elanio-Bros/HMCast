#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine;

public interface IPipelineFilterStep : IPipelineStep
{
    string Filter { get; }
}
