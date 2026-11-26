using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Extensions;
using ErsatzTV.Core.Interfaces.Repositories;
using LanguageExt;
using MediatR;

namespace ErsatzTV.Application.MediaItems;

public class GetMediaItemFilterDetailsHandler : IRequestHandler<GetMediaItemFilterDetails, Option<MediaItemFilterDetailsViewModel>>
{
    private readonly IMediaItemRepository _mediaItemRepository;
    private readonly IMediaCollectionRepository _mediaCollectionRepository;

    public GetMediaItemFilterDetailsHandler(
        IMediaItemRepository mediaItemRepository,
        IMediaCollectionRepository mediaCollectionRepository)
    {
        _mediaItemRepository = mediaItemRepository;
        _mediaCollectionRepository = mediaCollectionRepository;
    }

    public async Task<Option<MediaItemFilterDetailsViewModel>> Handle(
        GetMediaItemFilterDetails request,
        CancellationToken cancellationToken)
    {
        Option<MediaItem> maybeMediaItem = await _mediaItemRepository.GetForFilterDetails(
            request.MediaItemId,
            cancellationToken);

        if (maybeMediaItem.IsNone)
        {
            return Option<MediaItemFilterDetailsViewModel>.None;
        }

        MediaItem mediaItem = maybeMediaItem.First();

        MediaItem fullItem = (await _mediaCollectionRepository.GetMovie(mediaItem.Id)).Cast<MediaItem>().FirstOrDefault()
            ?? (await _mediaCollectionRepository.GetEpisode(mediaItem.Id)).Cast<MediaItem>().FirstOrDefault()
            ?? (await _mediaCollectionRepository.GetOtherVideo(mediaItem.Id)).Cast<MediaItem>().FirstOrDefault()
            ?? (await _mediaCollectionRepository.GetSong(mediaItem.Id)).Cast<MediaItem>().FirstOrDefault()
            ?? (await _mediaCollectionRepository.GetMusicVideo(mediaItem.Id)).Cast<MediaItem>().FirstOrDefault()
            ?? (await _mediaCollectionRepository.GetImage(mediaItem.Id)).Cast<MediaItem>().FirstOrDefault()
            ?? mediaItem;

        NamedMediaItemViewModel vm = Mapper.ProjectToViewModel(fullItem);

        int? libraryId = mediaItem.LibraryPath?.LibraryId;
        string folder = null;

        string rawPath = fullItem.GetPath();
        string libraryRoot = mediaItem.LibraryPath?.Path;

        if (!string.IsNullOrWhiteSpace(rawPath) && !string.IsNullOrWhiteSpace(libraryRoot))
        {
            string normRaw = rawPath.Replace('\\', '/').Trim('/');
            string normRoot = libraryRoot.Replace('\\', '/').Trim('/');
            if (normRaw.StartsWith(normRoot + "/", StringComparison.OrdinalIgnoreCase))
            {
                string rel = normRaw.Substring(normRoot.Length + 1);
                int lastSlash = rel.LastIndexOf('/');
                if (lastSlash > 0)
                {
                    folder = rel.Substring(0, lastSlash);
                }
            }
        }

        List<int> collectionIds = mediaItem.Collections?.Select(c => c.Id).ToList() ?? new List<int>();

        return new MediaItemFilterDetailsViewModel(
            mediaItem.Id,
            vm.Name,
            libraryId,
            folder,
            collectionIds
        );
    }
}
