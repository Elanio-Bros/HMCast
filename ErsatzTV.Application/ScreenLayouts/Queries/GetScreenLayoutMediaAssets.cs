using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using MediatR;

namespace ErsatzTV.Application.ScreenLayouts.Queries;

public record ScreenLayoutMediaAssetItem(
    int Id,
    string Name,
    string Path,
    ScreenLayoutElementType Kind);

public record GetScreenLayoutMediaAssets(ScreenLayoutElementType? FilterType = null)
    : IRequest<List<ScreenLayoutMediaAssetItem>>;

public class GetScreenLayoutMediaAssetsHandler(IScreenLayoutRepository screenLayoutRepository)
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
        var result = new List<ScreenLayoutMediaAssetItem>();

        // 1. Imagens da biblioteca
        if (request.FilterType == null || request.FilterType == ScreenLayoutElementType.Image)
        {
            List<ScreenLayoutMediaAssetSource> images =
                await screenLayoutRepository.GetImageAssets(cancellationToken);

            foreach (ScreenLayoutMediaAssetSource img in images)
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
            List<ScreenLayoutMediaAssetSource> otherVideos =
                await screenLayoutRepository.GetOtherVideoAssets(cancellationToken);

            foreach (ScreenLayoutMediaAssetSource v in otherVideos)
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

            List<ScreenLayoutMediaAssetSource> movies =
                await screenLayoutRepository.GetMovieAssets(cancellationToken);

            foreach (ScreenLayoutMediaAssetSource m in movies)
            {
                string ext = Path.GetExtension(m.Path);
                if (string.IsNullOrEmpty(ext) || VideoExtensions.Contains(ext))
                {
                    string title = !string.IsNullOrWhiteSpace(m.Title) ? m.Title : Path.GetFileName(m.Path);
                    string name = m.Year.HasValue ? $"{title} ({m.Year.Value})" : title;
                    result.Add(new ScreenLayoutMediaAssetItem(m.Id, name, m.Path, ScreenLayoutElementType.Video));
                }
            }

            List<ScreenLayoutMediaAssetSource> episodes =
                await screenLayoutRepository.GetEpisodeAssets(cancellationToken);

            foreach (ScreenLayoutMediaAssetSource ep in episodes)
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
