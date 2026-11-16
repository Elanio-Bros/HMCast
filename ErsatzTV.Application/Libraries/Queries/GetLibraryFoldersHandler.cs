using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core.Comparison;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Extensions;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Infrastructure.Data;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ErsatzTV.Application.Libraries;

public class GetLibraryFoldersHandler : IRequestHandler<GetLibraryFolders, List<string>>
{
    private readonly IDbContextFactory<TvContext> _dbContextFactory;
    private readonly IMediaCollectionRepository _mediaCollectionRepository;

    public GetLibraryFoldersHandler(
        IDbContextFactory<TvContext> dbContextFactory,
        IMediaCollectionRepository mediaCollectionRepository)
    {
        _dbContextFactory = dbContextFactory;
        _mediaCollectionRepository = mediaCollectionRepository;
    }

    public async Task<List<string>> Handle(GetLibraryFolders request, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        List<string> libraryRoots = await dbContext.LibraryPaths
            .AsNoTracking()
            .Where(lp => lp.LibraryId == request.LibraryId)
            .Select(lp => lp.Path)
            .ToListAsync(cancellationToken);

        List<MediaItem> items = await _mediaCollectionRepository.GetItemsFromLibrary(request.LibraryId);

        var folders = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (MediaItem item in items)
        {
            string rawPath = item.GetPath();
            if (string.IsNullOrWhiteSpace(rawPath))
            {
                continue;
            }

            string normalizedPath = rawPath.Replace('\\', '/').Trim('/');

            string relativePath = normalizedPath;
            foreach (string root in libraryRoots)
            {
                if (string.IsNullOrWhiteSpace(root))
                {
                    continue;
                }

                string normalizedRoot = root.Replace('\\', '/').Trim('/');
                if (normalizedPath.StartsWith(normalizedRoot + "/", StringComparison.OrdinalIgnoreCase))
                {
                    relativePath = normalizedPath.Substring(normalizedRoot.Length + 1);
                    break;
                }
            }

            int lastSlash = relativePath.LastIndexOf('/');
            if (lastSlash > 0)
            {
                string dirPath = relativePath.Substring(0, lastSlash);
                string[] parts = dirPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
                string accumulated = string.Empty;

                foreach (string part in parts)
                {
                    accumulated = string.IsNullOrEmpty(accumulated) ? part : $"{accumulated}/{part}";
                    folders.Add(accumulated);
                }
            }
        }

        return folders.OrderBy(f => f, NaturalStringComparer.OrdinalIgnoreCase).ToList();
    }
}
