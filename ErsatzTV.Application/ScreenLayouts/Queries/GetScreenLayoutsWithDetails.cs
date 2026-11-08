using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Application.ScreenLayouts.Commands;
using ErsatzTV.Core.Domain;
using ErsatzTV.Infrastructure.Data;
using MediatR;
using Microsoft.EntityFrameworkCore;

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

public class GetScreenLayoutsWithDetailsHandler(IDbContextFactory<TvContext> dbContextFactory)
    : IRequestHandler<GetScreenLayoutsWithDetails, List<ScreenLayoutDetailViewModel>>
{
    public async Task<List<ScreenLayoutDetailViewModel>> Handle(
        GetScreenLayoutsWithDetails request,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        var layouts = await dbContext.ScreenLayouts
            .AsNoTracking()
            .Include(l => l.Elements)
            .Include(l => l.Rules)
            .OrderBy(l => l.Name)
            .ToListAsync(cancellationToken);

        return layouts.Select(Mapper.ProjectToViewModel).ToList();
    }
}
