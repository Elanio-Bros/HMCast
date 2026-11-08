using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Infrastructure.Data;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ErsatzTV.Application.ScreenLayouts.Queries;

public record GetScreenLayouts : IRequest<List<ScreenLayoutViewModel>>;

public class GetScreenLayoutsHandler(IDbContextFactory<TvContext> dbContextFactory)
    : IRequestHandler<GetScreenLayouts, List<ScreenLayoutViewModel>>
{
    public async Task<List<ScreenLayoutViewModel>> Handle(
        GetScreenLayouts request,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.ScreenLayouts
            .AsNoTracking()
            .OrderBy(l => l.Name)
            .Select(l => new ScreenLayoutViewModel(l.Id, l.Name, l.AspectRatio ?? "16:9"))
            .ToListAsync(cancellationToken);
    }
}
