using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Scheduling;
using ErsatzTV.Infrastructure.Data;
using LanguageExt;
using MediatR;
using Microsoft.EntityFrameworkCore;
using static ErsatzTV.Application.Playouts.Mapper;

namespace ErsatzTV.Application.Playouts;

public class GetPagedPlayoutsHandler(
    IDbContextFactory<TvContext> dbContextFactory,
    IPlayoutCalendarEvaluator calendarEvaluator)
    : IRequestHandler<GetPagedPlayouts, PagedPlayoutsViewModel>
{
    public async Task<PagedPlayoutsViewModel> Handle(
        GetPagedPlayouts request,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        int count = await dbContext.Playouts.CountAsync(cancellationToken);

        IQueryable<Playout> query = dbContext.Playouts
            .AsNoTracking()
            .Include(p => p.Channel)
            .Include(p => p.ProgramSchedule)
            .Include(p => p.BuildStatus)
            .Include(p => p.CalendarRules)
            .Filter(p => p.Channel != null);

        if (!string.IsNullOrWhiteSpace(request.Query))
        {
            query = query.Where(p => EF.Functions.Like(p.Channel.Name, $"%{request.Query}%"));
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;

        List<Playout> playouts = await query
            .OrderBy(p => p.Channel.SortNumber)
            .Skip(request.PageNum * request.PageSize)
            .Take(request.PageSize)
            .ToListAsync(cancellationToken);

        List<PlayoutNameViewModel> page = playouts
            .Map(p => ProjectToViewModel(p, calendarEvaluator, now))
            .ToList();

        return new PagedPlayoutsViewModel(count, page);
    }
}
