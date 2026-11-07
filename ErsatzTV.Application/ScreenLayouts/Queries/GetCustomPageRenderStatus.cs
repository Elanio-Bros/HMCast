using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Streaming;
using MediatR;

namespace ErsatzTV.Application.ScreenLayouts.Queries;

public record GetCustomPageRenderStatus(string Hash) : IRequest<CustomPageRenderResult>;

public class GetCustomPageRenderStatusHandler(ICustomPageRenderer customPageRenderer)
    : IRequestHandler<GetCustomPageRenderStatus, CustomPageRenderResult>
{
    public Task<CustomPageRenderResult> Handle(
        GetCustomPageRenderStatus request,
        CancellationToken cancellationToken)
    {
        CustomPageRenderResult result = customPageRenderer.GetStatusByHash(request.Hash);
        return Task.FromResult(result);
    }
}
