using System.Globalization;
using ErsatzTV.Core.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;

namespace ErsatzTV.Infrastructure.Data.Repositories;

public class PlayoutRepository(IDbContextFactory<TvContext> dbContextFactory) : IPlayoutRepository
{
    public async Task<List<int>> GetAllPlayoutIdsOrderedByChannelNumber(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var playouts = await dbContext.Playouts
            .AsNoTracking()
            .Select(p => new { p.Id, ChannelNumber = p.Channel.Number })
            .ToListAsync(cancellationToken);

        return playouts
            .OrderBy(p => decimal.Parse(p.ChannelNumber, CultureInfo.InvariantCulture))
            .Select(p => p.Id)
            .ToList();
    }
}
