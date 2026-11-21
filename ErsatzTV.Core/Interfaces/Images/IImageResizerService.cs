using CliWrap;

namespace ErsatzTV.Core.Interfaces.Images;

public interface IImageResizerService
{
    Task<Command> ResizeImage(
        string ffmpegPath,
        string inputFile,
        string outputFile,
        int height,
        CancellationToken cancellationToken);
}
