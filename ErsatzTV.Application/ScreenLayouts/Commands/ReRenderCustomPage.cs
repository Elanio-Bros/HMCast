using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Streaming;
using MediatR;

namespace ErsatzTV.Application.ScreenLayouts.Commands;

public record ReRenderCustomPage(CustomPageRenderRequest Request) : IRequest<CustomPageRenderResult>;

public class ReRenderCustomPageHandler(ICustomPageRenderer customPageRenderer)
    : IRequestHandler<ReRenderCustomPage, CustomPageRenderResult>
{
    public Task<CustomPageRenderResult> Handle(
        ReRenderCustomPage request,
        CancellationToken cancellationToken)
    {
        string hash = customPageRenderer.ComputeHash(request.Request);

        // Remove arquivos de cache prévios se existirem
        string movPath = Path.Combine(FileSystemLayout.ScreenLayoutCacheFolder, $"{hash}.mov");
        string pngPath = Path.Combine(FileSystemLayout.ScreenLayoutCacheFolder, $"{hash}.png");
        try { if (File.Exists(movPath)) File.Delete(movPath); } catch { }
        try { if (File.Exists(pngPath)) File.Delete(pngPath); } catch { }

        customPageRenderer.EnqueueRender(request.Request, force: true);
        CustomPageRenderResult result = customPageRenderer.GetStatusByHash(hash);
        return Task.FromResult(result);
    }
}
