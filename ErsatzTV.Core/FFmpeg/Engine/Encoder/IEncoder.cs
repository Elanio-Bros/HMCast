#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine.Encoder;

public interface IEncoder : IPipelineFilterStep
{
    string Name { get; }
    StreamKind Kind { get; }
}
