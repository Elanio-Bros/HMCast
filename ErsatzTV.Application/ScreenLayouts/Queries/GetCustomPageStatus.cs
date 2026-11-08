using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core.Interfaces.Streaming;
using MediatR;

namespace ErsatzTV.Application.ScreenLayouts.Queries;

public record GetCustomPageStatus(CustomPageRenderRequest Request) : IRequest<CustomPageRenderResult>;

public class GetCustomPageStatusHandler(ICustomPageRenderer customPageRenderer)
    : IRequestHandler<GetCustomPageStatus, CustomPageRenderResult>
{
    public Task<CustomPageRenderResult> Handle(
        GetCustomPageStatus request,
        CancellationToken cancellationToken)
    {
        string hash = customPageRenderer.ComputeHash(request.Request);
        CustomPageRenderResult result = customPageRenderer.GetStatusByHash(hash);
        return Task.FromResult(result);
    }
}
