#nullable enable
using ErsatzTV.Core.FFmpeg.Engine.Environment;

namespace ErsatzTV.Core.FFmpeg.Engine.OutputFormat;

public class OutputFormatAss : IPipelineStep
{
    public EnvironmentVariable[] EnvironmentVariables => [];
    public string[] GlobalOptions => [];
    public string[] InputOptions(InputFile inputFile) => [];
    public string[] FilterOptions => [];
    public string[] OutputOptions => ["-f", "ass"];
    public FrameState NextState(FrameState currentState) => currentState;
}
