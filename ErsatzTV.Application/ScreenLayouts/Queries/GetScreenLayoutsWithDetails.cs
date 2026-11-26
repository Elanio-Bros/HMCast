using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Application.ScreenLayouts.Commands;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using MediatR;

namespace ErsatzTV.Application.ScreenLayouts.Queries;

public class ScreenLayoutDetailViewModel
{
    public int Id { get; set; }
    public string Name { get; set; }
    public string AspectRatio { get; set; } = "16:9";
    public List<ScreenLayoutElementDto> Elements { get; set; } = [];
    public List<ScreenLayoutRuleDto> Rules { get; set; } = [];
}

public record GetScreenLayoutsWithDetails : IRequest<List<ScreenLayoutDetailViewModel>>;

public class GetScreenLayoutsWithDetailsHandler(IScreenLayoutRepository screenLayoutRepository)
    : IRequestHandler<GetScreenLayoutsWithDetails, List<ScreenLayoutDetailViewModel>>
{
    public async Task<List<ScreenLayoutDetailViewModel>> Handle(
        GetScreenLayoutsWithDetails request,
        CancellationToken cancellationToken)
    {
        List<ScreenLayout> layouts = await screenLayoutRepository.GetAllWithDetails(cancellationToken);
        return layouts.Select(Mapper.ProjectToViewModel).ToList();
    }
}
