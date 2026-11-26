using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.Images;

public class GetImageFoldersHandler(IImageRepository imageRepository)
    : IRequestHandler<GetImageFolders, List<ImageFolderViewModel>>
{
    public async Task<List<ImageFolderViewModel>> Handle(GetImageFolders request, CancellationToken cancellationToken)
    {
        int? parentId = null;
        foreach (int libraryFolderId in request.LibraryFolderId)
        {
            parentId = libraryFolderId;
        }

        List<ImageFolderInfo> folders = await imageRepository.GetImageFolders(parentId, cancellationToken);
        return folders.Map(f => Mapper.ProjectToViewModel(f.Folder, f.ChildCount, f.ImageCount)).ToList();
    }
}
