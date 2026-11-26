using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Infrastructure.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace ErsatzTV.Infrastructure.Data.Repositories;

public class FFmpegProfileRepository : IFFmpegProfileRepository
{
    private readonly IDbContextFactory<TvContext> _dbContextFactory;

    public FFmpegProfileRepository(IDbContextFactory<TvContext> dbContextFactory) =>
        _dbContextFactory = dbContextFactory;

    public async Task<FFmpegProfile> Copy(int ffmpegProfileId, string name)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync();
        FFmpegProfile ffmpegProfile = await dbContext.FFmpegProfiles.FindAsync(ffmpegProfileId);

        PropertyValues values = dbContext.Entry(ffmpegProfile).CurrentValues.Clone();
        values["Id"] = 0;

        var clone = new FFmpegProfile();
        await dbContext.AddAsync(clone);
        dbContext.Entry(clone).CurrentValues.SetValues(values);
        clone.Name = name;

        await dbContext.SaveChangesAsync();
        await dbContext.Entry(clone).Reference(f => f.Resolution).LoadAsync();

        return clone;
    }

    public async Task<List<FFmpegProfile>> GetAll(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.FFmpegProfiles
            .AsNoTracking()
            .Include(p => p.Resolution)
            .ToListAsync(cancellationToken);
    }

    public async Task<Option<FFmpegProfile>> GetById(int id, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.FFmpegProfiles
            .AsNoTracking()
            .Include(p => p.Resolution)
            .SelectOneAsync(p => p.Id, p => p.Id == id, cancellationToken);
    }

    public async Task<bool> Exists(int id, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.FFmpegProfiles
            .AsNoTracking()
            .AnyAsync(p => p.Id == id, cancellationToken);
    }

    public async Task<bool> ExistsByName(string name, int? excludeId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.FFmpegProfiles
            .AsNoTracking()
            .AnyAsync(
                ff => ff.Name == name && (!excludeId.HasValue || ff.Id != excludeId.Value),
                cancellationToken);
    }

    public async Task<int> Create(FFmpegProfile ffmpegProfile, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        await dbContext.FFmpegProfiles.AddAsync(ffmpegProfile, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return ffmpegProfile.Id;
    }

    public async Task Update(FFmpegProfile ffmpegProfile, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        dbContext.Entry(ffmpegProfile).State = EntityState.Modified;
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task Delete(int id, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        FFmpegProfile ffmpegProfile = await dbContext.FFmpegProfiles.FindAsync([id], cancellationToken);
        if (ffmpegProfile is not null)
        {
            dbContext.FFmpegProfiles.Remove(ffmpegProfile);
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }
}
