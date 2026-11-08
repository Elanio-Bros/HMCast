using ErsatzTV.Core.Domain;
using ErsatzTV.Infrastructure.Data;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ErsatzTV.Application.MediaCollections;

public class GetPagedExternalCollectionsHandler(IDbContextFactory<TvContext> dbContextFactory)
    : IRequestHandler<GetPagedExternalCollections, PagedExternalCollectionsViewModel>
{
    public async Task<PagedExternalCollectionsViewModel> Handle(
        GetPagedExternalCollections request,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        IQueryable<ExternalCollection> query = dbContext.ExternalCollections.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(request.Query))
        {
            query = query.Where(e =>
                EF.Functions.Like(e.Name, $"%{request.Query}%") ||
                EF.Functions.Like(e.ExternalId, $"%{request.Query}%") ||
                EF.Functions.Like(e.Url, $"%{request.Query}%"));
        }

        int count = await query.CountAsync(cancellationToken);

        List<ExternalCollectionViewModel> page = await query
            .OrderBy(e => e.Name)
            .Skip(request.PageNum * request.PageSize)
            .Take(request.PageSize)
            .Select(e => new ExternalCollectionViewModel(
                e.Id,
                e.Name,
                e.Description,
                e.Provider,
                e.ExternalId,
                e.Url,
                e.AutoSync,
                e.SyncFrequencyHours,
                e.LastSync,
                e.LastSyncResult,
                e.ItemCount,
                e.CollectionId))
            .ToListAsync(cancellationToken);

        return new PagedExternalCollectionsViewModel(count, page);
    }
}
