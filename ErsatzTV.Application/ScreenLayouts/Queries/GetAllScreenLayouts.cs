using ErsatzTV.Core.Interfaces.Repositories;
using MediatR;

namespace ErsatzTV.Application.ScreenLayouts.Queries;

public record ScreenLayoutViewModel(int Id, string Name, string AspectRatio = "16:9");

public record GetAllScreenLayouts : IRequest<List<ScreenLayoutViewModel>>;

public class GetAllScreenLayoutsHandler(IScreenLayoutRepository screenLayoutRepository)
    : IRequestHandler<GetAllScreenLayouts, List<ScreenLayoutViewModel>>
{
    public async Task<List<ScreenLayoutViewModel>> Handle(GetAllScreenLayouts request, CancellationToken cancellationToken)
    {
        List<ScreenLayoutSummary> summaries = await screenLayoutRepository.GetAllSummaries(cancellationToken);
        return summaries.Select(l => new ScreenLayoutViewModel(l.Id, l.Name, l.AspectRatio)).ToList();
    }
}
