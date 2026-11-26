using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;

namespace ErsatzTV.Infrastructure.Data.Repositories;

public class ScreenLayoutRepository(IDbContextFactory<TvContext> dbContextFactory) : IScreenLayoutRepository
{
    public async Task<List<ScreenLayoutSummary>> GetAllSummaries(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.ScreenLayouts
            .AsNoTracking()
            .OrderBy(l => l.Name)
            .Select(l => new ScreenLayoutSummary(l.Id, l.Name, l.AspectRatio ?? "16:9"))
            .ToListAsync(cancellationToken);
    }

    public async Task<Option<ScreenLayout>> GetByIdWithDetails(int id, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.ScreenLayouts
            .AsNoTracking()
            .Include(l => l.Elements)
            .Include(l => l.Rules)
            .FirstOrDefaultAsync(l => l.Id == id, cancellationToken)
            .Map(Optional);
    }

    public async Task<List<ScreenLayout>> GetAllWithDetails(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.ScreenLayouts
            .AsNoTracking()
            .Include(l => l.Elements)
            .Include(l => l.Rules)
            .OrderBy(l => l.Name)
            .ToListAsync(cancellationToken);
    }

    public async Task Delete(int id, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        ScreenLayout layout = await dbContext.ScreenLayouts
            .Include(l => l.Elements)
            .Include(l => l.Rules)
            .FirstOrDefaultAsync(l => l.Id == id, cancellationToken);

        if (layout != null)
        {
            dbContext.ScreenLayoutRules.RemoveRange(layout.Rules);
            dbContext.ScreenLayoutElements.RemoveRange(layout.Elements);
            dbContext.ScreenLayouts.Remove(layout);
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task<Option<ScreenLayout>> Save(
        int id,
        string name,
        string aspectRatio,
        List<ScreenLayoutElement> elements,
        List<(ScreenLayoutRule Rule, int SourceElementId)> rules,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        ScreenLayout layout;
        if (id == 0)
        {
            layout = new ScreenLayout
            {
                Name = name,
                AspectRatio = aspectRatio,
                Elements = new List<ScreenLayoutElement>(),
                Rules = new List<ScreenLayoutRule>()
            };
            await dbContext.ScreenLayouts.AddAsync(layout, cancellationToken);
        }
        else
        {
            layout = await dbContext.ScreenLayouts
                .Include(l => l.Elements)
                .Include(l => l.Rules)
                .FirstOrDefaultAsync(l => l.Id == id, cancellationToken);

            if (layout == null)
            {
                return None;
            }

            layout.Name = name;
            layout.AspectRatio = aspectRatio;

            dbContext.ScreenLayoutRules.RemoveRange(layout.Rules);
            dbContext.ScreenLayoutElements.RemoveRange(layout.Elements);
            layout.Rules.Clear();
            layout.Elements.Clear();
        }

        foreach (ScreenLayoutElement element in elements)
        {
            layout.Elements.Add(element);
        }

        foreach ((ScreenLayoutRule rule, int _) in rules)
        {
            layout.Rules.Add(rule);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return layout;
    }

    public async Task UpdateElementContentPaths(
        Dictionary<int, string> contentPaths,
        CancellationToken cancellationToken)
    {
        if (contentPaths.Count == 0)
        {
            return;
        }

        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        List<int> ids = contentPaths.Keys.ToList();
        List<ScreenLayoutElement> elements = await dbContext.ScreenLayoutElements
            .Where(e => ids.Contains(e.Id))
            .ToListAsync(cancellationToken);

        foreach (ScreenLayoutElement el in elements)
        {
            if (contentPaths.TryGetValue(el.Id, out string path))
            {
                el.ContentPath = path;
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<List<ScreenLayoutMediaAssetSource>> GetImageAssets(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Images
            .AsNoTracking()
            .Select(img => new
            {
                img.Id,
                Title = img.ImageMetadata.Select(m => m.Title).FirstOrDefault(),
                Path = img.MediaVersions
                    .SelectMany(v => v.MediaFiles)
                    .Select(f => f.Path)
                    .FirstOrDefault()
            })
            .Where(x => !string.IsNullOrEmpty(x.Path))
            .Select(x => new ScreenLayoutMediaAssetSource(x.Id, x.Title, x.Path, null, null, null, null))
            .ToListAsync(cancellationToken);
    }

    public async Task<List<ScreenLayoutMediaAssetSource>> GetOtherVideoAssets(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.OtherVideos
            .AsNoTracking()
            .Select(ov => new
            {
                ov.Id,
                Title = ov.OtherVideoMetadata.Select(m => m.Title).FirstOrDefault(),
                Path = ov.MediaVersions
                    .SelectMany(v => v.MediaFiles)
                    .Select(f => f.Path)
                    .FirstOrDefault()
            })
            .Where(x => !string.IsNullOrEmpty(x.Path))
            .Select(x => new ScreenLayoutMediaAssetSource(x.Id, x.Title, x.Path, null, null, null, null))
            .ToListAsync(cancellationToken);
    }

    public async Task<List<ScreenLayoutMediaAssetSource>> GetMovieAssets(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Movies
            .AsNoTracking()
            .Select(m => new
            {
                m.Id,
                Title = m.MovieMetadata.Select(meta => meta.Title).FirstOrDefault(),
                Year = m.MovieMetadata.Select(meta => meta.Year).FirstOrDefault(),
                Path = m.MediaVersions
                    .SelectMany(v => v.MediaFiles)
                    .Select(f => f.Path)
                    .FirstOrDefault()
            })
            .Where(x => !string.IsNullOrEmpty(x.Path))
            .Select(x => new ScreenLayoutMediaAssetSource(x.Id, x.Title, x.Path, x.Year, null, null, null))
            .ToListAsync(cancellationToken);
    }

    public async Task<List<ScreenLayoutMediaAssetSource>> GetEpisodeAssets(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Episodes
            .AsNoTracking()
            .Select(ep => new
            {
                ep.Id,
                Title = ep.EpisodeMetadata.Select(meta => meta.Title).FirstOrDefault(),
                ShowTitle = ep.Season.Show.ShowMetadata.Select(meta => meta.Title).FirstOrDefault(),
                SeasonNumber = ep.Season.SeasonNumber,
                EpisodeNumber = ep.EpisodeMetadata.Select(meta => meta.EpisodeNumber).FirstOrDefault(),
                Path = ep.MediaVersions
                    .SelectMany(v => v.MediaFiles)
                    .Select(f => f.Path)
                    .FirstOrDefault()
            })
            .Where(x => !string.IsNullOrEmpty(x.Path))
            .Select(x => new ScreenLayoutMediaAssetSource(
                x.Id,
                x.Title,
                x.Path,
                null,
                x.ShowTitle,
                x.SeasonNumber,
                x.EpisodeNumber))
            .ToListAsync(cancellationToken);
    }
}
