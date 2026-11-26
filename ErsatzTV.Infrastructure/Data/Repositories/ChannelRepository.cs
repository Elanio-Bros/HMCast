using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;

namespace ErsatzTV.Infrastructure.Data.Repositories;

public class ChannelRepository(IDbContextFactory<TvContext> dbContextFactory) : IChannelRepository
{
    public async Task<Option<Channel>> GetChannel(int id)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync();
        return await dbContext.Channels
            .AsNoTracking()
            .Include(c => c.Artwork)
            .Include(c => c.FallbackSlate)
            .OrderBy(c => c.Id)
            .SingleOrDefaultAsync(c => c.Id == id)
            .Map(Optional);
    }

    public async Task<Option<Channel>> GetByNumber(string number)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync();
        return await dbContext.Channels
            .AsNoTracking()
            .Include(c => c.FFmpegProfile)
            .ThenInclude(p => p.Resolution)
            .Include(c => c.Artwork)
            .Include(c => c.FallbackSlate)
            .Include(c => c.Playouts)
            .ThenInclude(p => p.CalendarRules)
            .Include(c => c.Playouts)
            .ThenInclude(p => p.Items)
            .ThenInclude(pi => (pi.MediaItem as Movie).MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(c => c.Playouts)
            .ThenInclude(p => p.Items)
            .ThenInclude(pi => (pi.MediaItem as Episode).MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(c => c.Playouts)
            .ThenInclude(p => p.Items)
            .ThenInclude(pi => (pi.MediaItem as MusicVideo).MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(c => c.Playouts)
            .ThenInclude(p => p.Items)
            .ThenInclude(pi => (pi.MediaItem as OtherVideo).MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(c => c.Playouts)
            .ThenInclude(p => p.Items)
            .ThenInclude(pi => (pi.MediaItem as Song).MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .OrderBy(c => c.Number)
            .SingleOrDefaultAsync(c => c.Number == number)
            .Map(Optional);
    }

    public async Task<List<Channel>> GetAll(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Channels
            .AsNoTracking()
            .Include(c => c.FFmpegProfile)
            .Include(c => c.Artwork)
            .Include(c => c.FallbackSlate)
            .Include(c => c.Playouts)
            .ThenInclude(p => p.CalendarRules)
            .Include(c => c.MirrorSourceChannel)
            .ThenInclude(mc => mc.Playouts)
            .ThenInclude(p => p.CalendarRules)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<string>> GetAllNumbers(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Channels
            .AsNoTracking()
            .Select(c => c.Number)
            .ToListAsync(cancellationToken);
    }

    public async Task<int> CountByFFmpegProfileId(int ffmpegProfileId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Channels
            .AsNoTracking()
            .CountAsync(c => c.FFmpegProfileId == ffmpegProfileId, cancellationToken);
    }

    public async Task<List<string>> GetNumbersByFFmpegProfileId(int ffmpegProfileId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Channels
            .AsNoTracking()
            .Where(c => c.FFmpegProfileId == ffmpegProfileId)
            .Select(c => c.Number)
            .ToListAsync(cancellationToken);
    }
}
