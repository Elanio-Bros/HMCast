#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine.InputOption;

public interface IInputOption : IPipelineStep
{
    bool AppliesTo(AudioInputFile audioInputFile);
    bool AppliesTo(VideoInputFile videoInputFile);
    bool AppliesTo(ConcatInputFile concatInputFile);
    bool AppliesTo(GraphicsEngineInput graphicsEngineInput);
}
