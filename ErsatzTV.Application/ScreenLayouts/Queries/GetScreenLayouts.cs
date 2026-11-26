using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core.Interfaces.Repositories;
using MediatR;

namespace ErsatzTV.Application.ScreenLayouts.Queries;

public record GetScreenLayouts : IRequest<List<ScreenLayoutViewModel>>;

public class GetScreenLayoutsHandler(IScreenLayoutRepository screenLayoutRepository)
    : IRequestHandler<GetScreenLayouts, List<ScreenLayoutViewModel>>
{
    public async Task<List<ScreenLayoutViewModel>> Handle(
        GetScreenLayouts request,
        CancellationToken cancellationToken)
    {
        List<ScreenLayoutSummary> summaries = await screenLayoutRepository.GetAllSummaries(cancellationToken);
        return summaries.Select(l => new ScreenLayoutViewModel(l.Id, l.Name, l.AspectRatio)).ToList();
    }
}
