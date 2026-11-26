using System.IO;
using ErsatzTV.Application.MediaItems;
using ErsatzTV.Core.Interfaces.Repositories;
using MediatR;

namespace ErsatzTV.Application.Channels;

public record GetFallbackMediaItems : IRequest<List<NamedMediaItemViewModel>>;

public class GetFallbackMediaItemsHandler(IChannelRepository channelRepository)
    : IRequestHandler<GetFallbackMediaItems, List<NamedMediaItemViewModel>>
{
    public async Task<List<NamedMediaItemViewModel>> Handle(
        GetFallbackMediaItems request,
        CancellationToken cancellationToken)
    {
        List<FallbackMediaItemEntry> entries = await channelRepository.GetFallbackMediaItems(cancellationToken);
        var result = new List<NamedMediaItemViewModel>(entries.Count);

        foreach (FallbackMediaItemEntry entry in entries)
        {
            switch (entry.KindLabel)
            {
                case "OtherVideo":
                {
                    string name = !string.IsNullOrWhiteSpace(entry.Title)
                        ? entry.Title
                        : (!string.IsNullOrWhiteSpace(entry.Path) ? Path.GetFileName(entry.Path) : $"Other Video {entry.Id}");
                    result.Add(new NamedMediaItemViewModel(entry.Id, $"[Vídeo] {name}"));
                    break;
                }
                case "Image":
                {
                    string name = !string.IsNullOrWhiteSpace(entry.Title)
                        ? entry.Title
                        : (!string.IsNullOrWhiteSpace(entry.Path) ? Path.GetFileName(entry.Path) : $"Image {entry.Id}");
                    result.Add(new NamedMediaItemViewModel(entry.Id, $"[Imagem] {name}"));
                    break;
                }
                case "Movie":
                {
                    string title = !string.IsNullOrWhiteSpace(entry.Title)
                        ? entry.Title
                        : (!string.IsNullOrWhiteSpace(entry.Path) ? Path.GetFileName(entry.Path) : $"Movie {entry.Id}");
                    string name = entry.Year.HasValue ? $"{title} ({entry.Year.Value})" : title;
                    result.Add(new NamedMediaItemViewModel(entry.Id, $"[Filme] {name}"));
                    break;
                }
                case "Episode":
                {
                    string epTitle = !string.IsNullOrWhiteSpace(entry.Title)
                        ? entry.Title
                        : (!string.IsNullOrWhiteSpace(entry.Path) ? Path.GetFileName(entry.Path) : $"Episode {entry.Id}");
                    string name = !string.IsNullOrWhiteSpace(entry.ShowTitle)
                        ? $"{entry.ShowTitle} S{entry.SeasonNumber:D2}E{entry.EpisodeNumber:D2} - {epTitle}"
                        : epTitle;
                    result.Add(new NamedMediaItemViewModel(entry.Id, $"[Episódio] {name}"));
                    break;
                }
            }
        }

        return result.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}
