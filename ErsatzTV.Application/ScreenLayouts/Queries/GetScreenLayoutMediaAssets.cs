using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core.Domain;
using ErsatzTV.Infrastructure.Data;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ErsatzTV.Application.ScreenLayouts.Queries;

public record ScreenLayoutMediaAssetItem(
    int Id,
    string Name,
    string Path,
    ScreenLayoutElementType Kind);

public record GetScreenLayoutMediaAssets(ScreenLayoutElementType? FilterType = null)
    : IRequest<List<ScreenLayoutMediaAssetItem>>;

public class GetScreenLayoutMediaAssetsHandler(IDbContextFactory<TvContext> dbContextFactory)
    : IRequestHandler<GetScreenLayoutMediaAssets, List<ScreenLayoutMediaAssetItem>>
{
    private static readonly System.Collections.Generic.HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".webm", ".mkv", ".mov", ".m4v"
    };

    private static readonly System.Collections.Generic.HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".gif", ".svg", ".bmp"
    };

    public async Task<List<ScreenLayoutMediaAssetItem>> Handle(
        GetScreenLayoutMediaAssets request,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var result = new List<ScreenLayoutMediaAssetItem>();

        // 1. Imagens da biblioteca
        if (request.FilterType == null || request.FilterType == ScreenLayoutElementType.Image)
        {
            var images = await dbContext.Images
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
                .ToListAsync(cancellationToken);

            foreach (var img in images)
            {
                string ext = Path.GetExtension(img.Path);
                if (string.IsNullOrEmpty(ext) || ImageExtensions.Contains(ext))
                {
                    string name = !string.IsNullOrWhiteSpace(img.Title)
                        ? img.Title
                        : Path.GetFileName(img.Path);
                    result.Add(new ScreenLayoutMediaAssetItem(img.Id, name, img.Path, ScreenLayoutElementType.Image));
                }
            }
        }

        // 2. Vídeos da biblioteca (OtherVideos, Movies, Episodes)
        if (request.FilterType == null || request.FilterType == ScreenLayoutElementType.Video)
        {
            var otherVideos = await dbContext.OtherVideos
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
                .ToListAsync(cancellationToken);

            foreach (var v in otherVideos)
            {
                string ext = Path.GetExtension(v.Path);
                if (string.IsNullOrEmpty(ext) || VideoExtensions.Contains(ext))
                {
                    string name = !string.IsNullOrWhiteSpace(v.Title)
                        ? v.Title
                        : Path.GetFileName(v.Path);
                    result.Add(new ScreenLayoutMediaAssetItem(v.Id, name, v.Path, ScreenLayoutElementType.Video));
                }
            }

            var movies = await dbContext.Movies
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
                .ToListAsync(cancellationToken);

            foreach (var m in movies)
            {
                string ext = Path.GetExtension(m.Path);
                if (string.IsNullOrEmpty(ext) || VideoExtensions.Contains(ext))
                {
                    string title = !string.IsNullOrWhiteSpace(m.Title) ? m.Title : Path.GetFileName(m.Path);
                    string name = m.Year.HasValue ? $"{title} ({m.Year.Value})" : title;
                    result.Add(new ScreenLayoutMediaAssetItem(m.Id, name, m.Path, ScreenLayoutElementType.Video));
                }
            }

            var episodes = await dbContext.Episodes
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
                .ToListAsync(cancellationToken);

            foreach (var ep in episodes)
            {
                string ext = Path.GetExtension(ep.Path);
                if (string.IsNullOrEmpty(ext) || VideoExtensions.Contains(ext))
                {
                    string epTitle = !string.IsNullOrWhiteSpace(ep.Title) ? ep.Title : Path.GetFileName(ep.Path);
                    string name = !string.IsNullOrWhiteSpace(ep.ShowTitle)
                        ? $"{ep.ShowTitle} S{ep.SeasonNumber:D2}E{ep.EpisodeNumber:D2} - {epTitle}"
                        : epTitle;
                    result.Add(new ScreenLayoutMediaAssetItem(ep.Id, name, ep.Path, ScreenLayoutElementType.Video));
                }
            }
        }

        return result.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}
