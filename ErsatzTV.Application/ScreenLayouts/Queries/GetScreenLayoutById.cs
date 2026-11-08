using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Infrastructure.Data;
using LanguageExt;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ErsatzTV.Application.ScreenLayouts.Queries;

public record GetScreenLayoutById(int Id) : IRequest<Option<ScreenLayoutDetailViewModel>>;

public class GetScreenLayoutByIdHandler(IDbContextFactory<TvContext> dbContextFactory)
    : IRequestHandler<GetScreenLayoutById, Option<ScreenLayoutDetailViewModel>>
{
    public async Task<Option<ScreenLayoutDetailViewModel>> Handle(
        GetScreenLayoutById request,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        var layout = await dbContext.ScreenLayouts
            .AsNoTracking()
            .Include(l => l.Elements)
            .Include(l => l.Rules)
            .FirstOrDefaultAsync(l => l.Id == request.Id, cancellationToken);

        if (layout == null)
        {
            return Option<ScreenLayoutDetailViewModel>.None;
        }

        return Mapper.ProjectToViewModel(layout);
    }
}
