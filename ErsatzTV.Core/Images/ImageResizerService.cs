using CliWrap;
using ErsatzTV.Core.Interfaces.Images;

namespace ErsatzTV.Core.Images;

public class ImageResizerService : IImageResizerService
{
    public Task<Command> ResizeImage(
        string ffmpegPath,
        string inputFile,
        string outputFile,
        int height,
        CancellationToken cancellationToken)
    {
        Command command = Cli.Wrap(ffmpegPath)
            .WithArguments(
            [
                "-nostdin",
                "-threads", "1",
                "-hide_banner",
                "-loglevel", "error",
                "-nostats",
                "-i", inputFile,
                "-filter_complex", $"scale=-1:{height}",
                "-y", outputFile
            ]);

        return Task.FromResult(command);
    }
}
