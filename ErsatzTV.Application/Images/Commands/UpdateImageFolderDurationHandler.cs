using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.Images;

public class UpdateImageFolderDurationHandler(IImageRepository imageRepository)
    : IRequestHandler<UpdateImageFolderDuration, double?>
{
    public async Task<double?> Handle(UpdateImageFolderDuration request, CancellationToken cancellationToken)
    {
        if (request.ImageFolderDuration.IfNone(1) < 0.01)
        {
            request = request with { ImageFolderDuration = 0.01 };
        }

        await imageRepository.UpdateImageFolderDuration(
            request.LibraryFolderId,
            request.ImageFolderDuration,
            cancellationToken);

        return request.ImageFolderDuration;
    }
}
