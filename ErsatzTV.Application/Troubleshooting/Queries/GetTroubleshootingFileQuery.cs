using System.IO.Abstractions;
using ErsatzTV.Core;

namespace ErsatzTV.Application.Troubleshooting;

public record GetTroubleshootingFileQuery(string FileName) : IRequest<Option<string>>;

public class GetTroubleshootingFileQueryHandler(IFileSystem fileSystem)
    : IRequestHandler<GetTroubleshootingFileQuery, Option<string>>
{
    public async Task<Option<string>> Handle(
        GetTroubleshootingFileQuery request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.FileName))
        {
            return None;
        }

        string safeFileName = Path.GetFileName(request.FileName);
        string fullPath = Path.Combine(FileSystemLayout.TranscodeTroubleshootingFolder, safeFileName);
        if (!fileSystem.File.Exists(fullPath))
        {
            return None;
        }

        string content = await fileSystem.File.ReadAllTextAsync(fullPath, cancellationToken);
        return Some(content);
    }
}
