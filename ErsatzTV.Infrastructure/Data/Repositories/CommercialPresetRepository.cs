using System.Globalization;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;

namespace ErsatzTV.Infrastructure.Data.Repositories;

public class CommercialPresetRepository(IDbContextFactory<TvContext> dbContextFactory) : ICommercialPresetRepository
{
    public async Task<List<CommercialPreset>> GetAll(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.CommercialPresets
            .AsNoTracking()
            .Include(c => c.Collection)
            .Include(c => c.MediaItem)
            .ToListAsync(cancellationToken);
    }

    public async Task<CommercialPreset> Create(CommercialPreset preset, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await dbContext.CommercialPresets.AddAsync(preset, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return preset;
    }

    public async Task<Option<CommercialPreset>> Update(CommercialPreset preset, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        CommercialPreset existing = await dbContext.CommercialPresets
            .FirstOrDefaultAsync(p => p.Id == preset.Id, cancellationToken);

        if (existing is null)
        {
            return None;
        }

        existing.Name = preset.Name;
        existing.Kind = preset.Kind;
        existing.CollectionId = preset.CollectionId;
        existing.MediaItemId = preset.MediaItemId;
        existing.TargetDuration = preset.TargetDuration;
        existing.PadSeconds = preset.PadSeconds;
        existing.StrictDuration = preset.StrictDuration;
        existing.PlaybackOrder = preset.PlaybackOrder;

        await dbContext.SaveChangesAsync(cancellationToken);
        return existing;
    }

    public async Task Delete(int id, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        CommercialPreset preset = await dbContext.CommercialPresets
            .FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

        if (preset is not null)
        {
            dbContext.CommercialPresets.Remove(preset);
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task<string> GetCollectionName(int collectionId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Collections
            .AsNoTracking()
            .Where(c => c.Id == collectionId)
            .Select(c => c.Name)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<string> GetMediaItemTitle(int mediaItemId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        string title = await dbContext.OtherVideoMetadata
            .AsNoTracking()
            .Where(ov => ov.OtherVideoId == mediaItemId)
            .Select(ov => ov.Title)
            .FirstOrDefaultAsync(cancellationToken);

        if (!string.IsNullOrWhiteSpace(title))
        {
            return title;
        }

        title = await dbContext.MovieMetadata
            .AsNoTracking()
            .Where(m => m.MovieId == mediaItemId)
            .Select(m => m.Title)
            .FirstOrDefaultAsync(cancellationToken);

        if (!string.IsNullOrWhiteSpace(title))
        {
            return title;
        }

        title = await dbContext.SongMetadata
            .AsNoTracking()
            .Where(s => s.SongId == mediaItemId)
            .Select(s => s.Title)
            .FirstOrDefaultAsync(cancellationToken);

        if (!string.IsNullOrWhiteSpace(title))
        {
            return title;
        }

        title = await dbContext.EpisodeMetadata
            .AsNoTracking()
            .Where(e => e.EpisodeId == mediaItemId)
            .Select(e => e.Title)
            .FirstOrDefaultAsync(cancellationToken);

        return title ?? mediaItemId.ToString(CultureInfo.InvariantCulture);
    }

    public async Task<Dictionary<int, string>> GetMediaItemTitles(
        IEnumerable<int> mediaItemIds,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        var ids = mediaItemIds.Distinct().ToList();
        var map = new Dictionary<int, string>();
        if (ids.Count == 0)
        {
            return map;
        }

        var ovTitles = await dbContext.OtherVideoMetadata
            .AsNoTracking()
            .Where(ov => ids.Contains(ov.OtherVideoId))
            .Select(ov => new { Id = ov.OtherVideoId, ov.Title })
            .ToListAsync(cancellationToken);

        foreach (var item in ovTitles)
        {
            if (!string.IsNullOrWhiteSpace(item.Title))
            {
                map[item.Id] = item.Title;
            }
        }

        var remaining = ids.Except(map.Keys).ToList();
        if (remaining.Count > 0)
        {
            var movieTitles = await dbContext.MovieMetadata
                .AsNoTracking()
                .Where(m => remaining.Contains(m.MovieId))
                .Select(m => new { Id = m.MovieId, m.Title })
                .ToListAsync(cancellationToken);

            foreach (var item in movieTitles)
            {
                if (!string.IsNullOrWhiteSpace(item.Title))
                {
                    map[item.Id] = item.Title;
                }
            }
        }

        remaining = ids.Except(map.Keys).ToList();
        if (remaining.Count > 0)
        {
            var songTitles = await dbContext.SongMetadata
                .AsNoTracking()
                .Where(s => remaining.Contains(s.SongId))
                .Select(s => new { Id = s.SongId, s.Title })
                .ToListAsync(cancellationToken);

            foreach (var item in songTitles)
            {
                if (!string.IsNullOrWhiteSpace(item.Title))
                {
                    map[item.Id] = item.Title;
                }
            }
        }

        remaining = ids.Except(map.Keys).ToList();
        if (remaining.Count > 0)
        {
            var epTitles = await dbContext.EpisodeMetadata
                .AsNoTracking()
                .Where(e => remaining.Contains(e.EpisodeId))
                .Select(e => new { Id = e.EpisodeId, e.Title })
                .ToListAsync(cancellationToken);

            foreach (var item in epTitles)
            {
                if (!string.IsNullOrWhiteSpace(item.Title))
                {
                    map[item.Id] = item.Title;
                }
            }
        }

        return map;
    }

    public async Task<List<(int MediaItemId, string Title)>> SearchMediaItems(
        string query,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var result = new List<(int MediaItemId, string Title)>();

        if (string.IsNullOrWhiteSpace(query))
        {
            var otherVideos = await dbContext.OtherVideoMetadata
                .AsNoTracking()
                .OrderBy(ov => ov.Title)
                .Take(25)
                .Select(ov => new { ov.OtherVideoId, ov.Title })
                .ToListAsync(cancellationToken);
            result.AddRange(otherVideos.Select(ov => (ov.OtherVideoId, ov.Title)));

            var movies = await dbContext.MovieMetadata
                .AsNoTracking()
                .OrderBy(m => m.Title)
                .Take(25)
                .Select(m => new { m.MovieId, m.Title })
                .ToListAsync(cancellationToken);
            result.AddRange(movies.Select(m => (m.MovieId, m.Title)));
        }
        else
        {
            var otherVideos = await dbContext.OtherVideoMetadata
                .AsNoTracking()
                .Where(ov => EF.Functions.Like(ov.Title, $"%{query}%"))
                .OrderBy(ov => ov.Title)
                .Take(25)
                .Select(ov => new { ov.OtherVideoId, ov.Title })
                .ToListAsync(cancellationToken);
            result.AddRange(otherVideos.Select(ov => (ov.OtherVideoId, ov.Title)));

            var movies = await dbContext.MovieMetadata
                .AsNoTracking()
                .Where(m => EF.Functions.Like(m.Title, $"%{query}%"))
                .OrderBy(m => m.Title)
                .Take(25)
                .Select(m => new { m.MovieId, m.Title })
                .ToListAsync(cancellationToken);
            result.AddRange(movies.Select(m => (m.MovieId, m.Title)));
        }

        return result;
    }
}
