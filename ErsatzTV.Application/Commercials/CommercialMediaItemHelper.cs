using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace ErsatzTV.Application.Commercials;

internal static class CommercialMediaItemHelper
{
    public static async Task<string> GetMediaItemTitleAsync(
        TvContext dbContext,
        int mediaItemId,
        CancellationToken cancellationToken)
    {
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

    public static async Task<Dictionary<int, string>> GetMediaItemTitlesAsync(
        TvContext dbContext,
        IEnumerable<int> mediaItemIds,
        CancellationToken cancellationToken)
    {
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
}
