#nullable enable
using ErsatzTV.Core.FFmpeg.Engine.Environment;

namespace ErsatzTV.Core.FFmpeg.Engine;

public interface IPipelineStep
{
    EnvironmentVariable[] EnvironmentVariables { get; }
    string[] GlobalOptions { get; }
    string[] FilterOptions { get; }
    string[] OutputOptions { get; }
    string[] InputOptions(InputFile inputFile);

    FrameState NextState(FrameState currentState);
}
