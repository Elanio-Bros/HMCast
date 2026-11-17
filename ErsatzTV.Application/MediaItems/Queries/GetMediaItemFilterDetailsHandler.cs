using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Extensions;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Infrastructure.Data;
using LanguageExt;
using MediatR;
using Microsoft.EntityFrameworkCore;
using static LanguageExt.Prelude;

namespace ErsatzTV.Application.MediaItems;

public class GetMediaItemFilterDetailsHandler : IRequestHandler<GetMediaItemFilterDetails, Option<MediaItemFilterDetailsViewModel>>
{
    private readonly IDbContextFactory<TvContext> _dbContextFactory;
    private readonly IMediaCollectionRepository _mediaCollectionRepository;

    public GetMediaItemFilterDetailsHandler(
        IDbContextFactory<TvContext> dbContextFactory,
        IMediaCollectionRepository mediaCollectionRepository)
    {
        _dbContextFactory = dbContextFactory;
        _mediaCollectionRepository = mediaCollectionRepository;
    }

    public async Task<Option<MediaItemFilterDetailsViewModel>> Handle(
        GetMediaItemFilterDetails request,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        MediaItem mediaItem = await dbContext.MediaItems
            .AsNoTracking()
            .Include(m => m.LibraryPath)
            .Include(m => m.Collections)
            .FirstOrDefaultAsync(m => m.Id == request.MediaItemId, cancellationToken);

        if (mediaItem == null)
        {
            return Option<MediaItemFilterDetailsViewModel>.None;
        }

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
