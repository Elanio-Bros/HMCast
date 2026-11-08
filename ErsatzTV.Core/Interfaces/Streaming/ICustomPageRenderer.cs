using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core.Domain;

namespace ErsatzTV.Core.Interfaces.Streaming;

public record CustomPageRenderRequest(
    string HtmlContent,
    string CssContent,
    int? AnimationDurationSeconds,
    int AnimationFps,
    int Width,
    int Height);

public record CustomPageRenderResult(
    string Hash,
    CustomPageRenderStatus Status,
    string ContentPath,
    bool IsVideo,
    string ErrorMessage = null);

public interface ICustomPageRenderer
{
    string ComputeHash(CustomPageRenderRequest request);
    CustomPageRenderResult GetCachedResult(CustomPageRenderRequest request);
    CustomPageRenderResult GetStatusByHash(string hash);
    void EnqueueRender(CustomPageRenderRequest request, bool force = false);
    Task<CustomPageRenderResult> RenderAsync(CustomPageRenderRequest request, CancellationToken cancellationToken = default);
}
