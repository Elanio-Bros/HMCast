using Dapper;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Infrastructure.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ErsatzTV.Infrastructure.Data.Repositories;

public class ResolutionRepository(IDbContextFactory<TvContext> dbContextFactory) : IResolutionRepository
{
    public async Task<List<Resolution>> GetAll(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Resolutions
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }

    public async Task<Option<Resolution>> GetByName(string name, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Resolutions
            .AsNoTracking()
            .SelectOneAsync(r => r.Name, r => r.Name == name, cancellationToken);
    }

    public async Task<bool> Exists(int id, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Resolutions
            .AsNoTracking()
            .AnyAsync(r => r.Id == id, cancellationToken);
    }

    public async Task<bool> Exists(int width, int height, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Resolutions
            .AsNoTracking()
            .AnyAsync(r => r.Height == height && r.Width == width, cancellationToken);
    }

    public async Task<Option<BaseError>> Create(Resolution resolution, CancellationToken cancellationToken)
    {
        try
        {
            await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
            await dbContext.Resolutions.AddAsync(resolution, cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
            return Option<BaseError>.None;
        }
        catch (Exception ex)
        {
            return BaseError.New(ex.Message);
        }
    }

    public async Task<Option<BaseError>> DeleteCustom(int resolutionId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        Option<Resolution> maybeResolution = await dbContext.Resolutions
            .AsNoTracking()
            .SelectOneAsync(p => p.Id, p => p.Id == resolutionId && p.IsCustom == true, cancellationToken);

        foreach (Resolution resolution in maybeResolution)
        {
            // reset any ffmpeg profiles using this resolution to 1920x1080
            await dbContext.Connection.ExecuteAsync(
                @"UPDATE FFmpegProfile SET ResolutionId = 3 WHERE ResolutionId = @ResolutionId",
                new { ResolutionId = resolutionId });

            dbContext.Resolutions.Remove(resolution);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return maybeResolution.IsNone
            ? BaseError.New($"Resolution {resolutionId} does not exist.")
            : Option<BaseError>.None;
    }
}
