using System.IO;
using ErsatzTV.Application.MediaItems;
using ErsatzTV.Core.Domain;
using ErsatzTV.Infrastructure.Data;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ErsatzTV.Application.Channels;

public record GetFallbackMediaItems : IRequest<List<NamedMediaItemViewModel>>;

public class GetFallbackMediaItemsHandler(IDbContextFactory<TvContext> dbContextFactory)
    : IRequestHandler<GetFallbackMediaItems, List<NamedMediaItemViewModel>>
{
    public async Task<List<NamedMediaItemViewModel>> Handle(
        GetFallbackMediaItems request,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        var result = new List<NamedMediaItemViewModel>();

        // 1. OtherVideos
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
            .ToListAsync(cancellationToken);

        foreach (var v in otherVideos)
        {
            string name = !string.IsNullOrWhiteSpace(v.Title)
                ? v.Title
                : (!string.IsNullOrWhiteSpace(v.Path) ? Path.GetFileName(v.Path) : $"Other Video {v.Id}");
            result.Add(new NamedMediaItemViewModel(v.Id, $"[Vídeo] {name}"));
        }

        // 2. Images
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
            .ToListAsync(cancellationToken);

        foreach (var img in images)
        {
            string name = !string.IsNullOrWhiteSpace(img.Title)
                ? img.Title
                : (!string.IsNullOrWhiteSpace(img.Path) ? Path.GetFileName(img.Path) : $"Image {img.Id}");
            result.Add(new NamedMediaItemViewModel(img.Id, $"[Imagem] {name}"));
        }

        // 3. Movies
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
            .ToListAsync(cancellationToken);

        foreach (var m in movies)
        {
            string title = !string.IsNullOrWhiteSpace(m.Title) ? m.Title : (!string.IsNullOrWhiteSpace(m.Path) ? Path.GetFileName(m.Path) : $"Movie {m.Id}");
            string name = m.Year.HasValue ? $"{title} ({m.Year.Value})" : title;
            result.Add(new NamedMediaItemViewModel(m.Id, $"[Filme] {name}"));
        }

        // 4. Episodes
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
            .ToListAsync(cancellationToken);

        foreach (var ep in episodes)
        {
            string epTitle = !string.IsNullOrWhiteSpace(ep.Title) ? ep.Title : (!string.IsNullOrWhiteSpace(ep.Path) ? Path.GetFileName(ep.Path) : $"Episode {ep.Id}");
            string name = !string.IsNullOrWhiteSpace(ep.ShowTitle)
                ? $"{ep.ShowTitle} S{ep.SeasonNumber:D2}E{ep.EpisodeNumber:D2} - {epTitle}"
                : epTitle;
            result.Add(new NamedMediaItemViewModel(ep.Id, $"[Episódio] {name}"));
        }

        return result.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}
