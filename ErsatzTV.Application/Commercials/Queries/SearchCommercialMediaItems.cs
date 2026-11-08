using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Application.MediaItems;
using ErsatzTV.Infrastructure.Data;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ErsatzTV.Application.Commercials;

public record SearchCommercialMediaItems(string Query) : IRequest<List<NamedMediaItemViewModel>>;

public class SearchCommercialMediaItemsHandler(IDbContextFactory<TvContext> dbContextFactory)
    : IRequestHandler<SearchCommercialMediaItems, List<NamedMediaItemViewModel>>
{
    public async Task<List<NamedMediaItemViewModel>> Handle(
        SearchCommercialMediaItems request,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var result = new List<NamedMediaItemViewModel>();
        string query = request.Query?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(query))
        {
            var otherVideos = await dbContext.OtherVideoMetadata
                .AsNoTracking()
                .OrderBy(ov => ov.Title)
                .Take(25)
                .Select(ov => new NamedMediaItemViewModel(ov.OtherVideoId, ov.Title))
                .ToListAsync(cancellationToken);
            result.AddRange(otherVideos);

            var movies = await dbContext.MovieMetadata
                .AsNoTracking()
                .OrderBy(m => m.Title)
                .Take(25)
                .Select(m => new NamedMediaItemViewModel(m.MovieId, m.Title))
                .ToListAsync(cancellationToken);
            result.AddRange(movies);
        }
        else
        {
            var otherVideos = await dbContext.OtherVideoMetadata
                .AsNoTracking()
                .Where(ov => EF.Functions.Like(ov.Title, $"%{query}%"))
                .OrderBy(ov => ov.Title)
                .Take(25)
                .Select(ov => new NamedMediaItemViewModel(ov.OtherVideoId, ov.Title))
                .ToListAsync(cancellationToken);
            result.AddRange(otherVideos);

            var movies = await dbContext.MovieMetadata
                .AsNoTracking()
                .Where(m => EF.Functions.Like(m.Title, $"%{query}%"))
                .OrderBy(m => m.Title)
                .Take(25)
                .Select(m => new NamedMediaItemViewModel(m.MovieId, m.Title))
                .ToListAsync(cancellationToken);
            result.AddRange(movies);
        }

        return result;
    }
}
