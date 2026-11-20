#nullable enable
using ErsatzTV.Core.FFmpeg.Engine.Environment;

namespace ErsatzTV.Core.FFmpeg.Engine.OutputOption;

public class GopOutputOption(int gopSize) : IPipelineStep
{
    public EnvironmentVariable[] EnvironmentVariables => [];
    public string[] GlobalOptions => [];
    public string[] InputOptions(InputFile inputFile) => [];
    public string[] FilterOptions => [];

    public string[] OutputOptions => ["-g", $"{gopSize}"];

    public FrameState NextState(FrameState currentState) => currentState with
    {
        GopSize = gopSize
    };
}
