using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Infrastructure.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ErsatzTV.Infrastructure.Data.Repositories;

public class ProgramScheduleRepository(IDbContextFactory<TvContext> dbContextFactory) : IProgramScheduleRepository
{
    public async Task<List<ProgramSchedule>> GetAll(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.ProgramSchedules
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }

    public async Task<(int Count, List<ProgramSchedule> Items)> GetPaged(
        string query,
        int pageNum,
        int pageSize,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        int count = await dbContext.ProgramSchedules.CountAsync(cancellationToken);

        IQueryable<ProgramSchedule> dbQuery = dbContext.ProgramSchedules.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query))
        {
            dbQuery = dbQuery.Where(ps => EF.Functions.Like(ps.Name, $"%{query}%"));
        }

        List<ProgramSchedule> items = await dbQuery
            .OrderBy(ps => ps.Name)
            .Skip(pageNum * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (count, items);
    }

    public async Task<Option<ProgramSchedule>> GetById(int id, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.ProgramSchedules
            .AsNoTracking()
            .SelectOneAsync(ps => ps.Id, ps => ps.Id == id, cancellationToken);
    }

    public async Task<Option<ProgramSchedule>> GetByIdWithItems(int id, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.ProgramSchedules
            .AsNoTracking()
            .Include(ps => ps.Items)
            .SelectOneAsync(ps => ps.Id, ps => ps.Id == id, cancellationToken);
    }

    public async Task<Option<ProgramSchedule>> GetByIdWithItemsAndPlayouts(int id, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.ProgramSchedules
            .AsNoTracking()
            .Include(ps => ps.Items)
                .ThenInclude(i => i.Commercials)
            .Include(ps => ps.Playouts)
            .SelectOneAsync(ps => ps.Id, ps => ps.Id == id, cancellationToken);
    }

    public async Task<List<ProgramScheduleItem>> GetItemsWithDetails(
        int programScheduleId,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.ProgramScheduleItems
            .AsNoTracking()
            .Where(psi => psi.ProgramScheduleId == programScheduleId)
            .OrderBy(psi => psi.Index)
            .Include(i => i.Collection)
            .Include(i => i.SmartCollection)
            .Include(i => i.Playlist)
            .Include(i => i.ScreenLayout)
            .Include(i => i.Commercials)
                .ThenInclude(c => c.CommercialPreset)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Movie).MovieMetadata)
            .ThenInclude(mm => mm.Artwork)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Season).SeasonMetadata)
            .ThenInclude(sm => sm.Artwork)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Season).Show)
            .ThenInclude(s => s.ShowMetadata)
            .ThenInclude(sm => sm.Artwork)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Show).ShowMetadata)
            .ThenInclude(sm => sm.Artwork)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Artist).ArtistMetadata)
            .ToListAsync(cancellationToken);
    }

    public async Task<Option<ProgramScheduleItem>> GetItemWithCollectionsById(
        int itemId,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.ProgramScheduleItems
            .AsNoTracking()
            .AsSplitQuery()
            .Include(si => si.Collection)
            .Include(si => si.Playlist)
            .Include(si => si.SmartCollection)
            .SingleOrDefaultAsync(si => si.Id == itemId, cancellationToken)
            .Map(Optional);
    }

    public async Task<bool> ExistsByName(string name, int? excludeId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        IQueryable<ProgramSchedule> query = dbContext.ProgramSchedules.AsNoTracking();
        if (excludeId.HasValue)
        {
            query = query.Where(ps => ps.Id != excludeId.Value);
        }

        return await query.AnyAsync(ps => ps.Name == name, cancellationToken);
    }

    public async Task<List<string>> GetAllNames(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.ProgramSchedules
            .AsNoTracking()
            .Select(ps => ps.Name)
            .ToListAsync(cancellationToken);
    }

    public async Task<int> Create(ProgramSchedule programSchedule, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await dbContext.ProgramSchedules.AddAsync(programSchedule, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return programSchedule.Id;
    }

    public async Task Update(ProgramSchedule programSchedule, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        dbContext.ProgramSchedules.Update(programSchedule);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task Delete(int id, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        ProgramSchedule schedule = await dbContext.ProgramSchedules
            .SingleOrDefaultAsync(ps => ps.Id == id, cancellationToken);
        if (schedule is not null)
        {
            dbContext.ProgramSchedules.Remove(schedule);
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task<List<int>> GetPlayoutIdsByScheduleId(
        int programScheduleId,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Playouts
            .AsNoTracking()
            .Where(p => p.ProgramScheduleId == programScheduleId)
            .Select(p => p.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task AddItem(
        int programScheduleId,
        ProgramScheduleItem item,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        ProgramSchedule schedule = await dbContext.ProgramSchedules
            .Include(ps => ps.Items)
            .SingleOrDefaultAsync(ps => ps.Id == programScheduleId, cancellationToken);

        if (schedule is not null)
        {
            schedule.Items.Add(item);
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task ReplaceItems(
        int programScheduleId,
        List<ProgramScheduleItem> items,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        ProgramSchedule schedule = await dbContext.ProgramSchedules
            .Include(ps => ps.Items)
                .ThenInclude(i => i.Commercials)
            .SingleOrDefaultAsync(ps => ps.Id == programScheduleId, cancellationToken);

        if (schedule is not null)
        {
            dbContext.RemoveRange(schedule.Items);
            schedule.Items = items;
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }
}
