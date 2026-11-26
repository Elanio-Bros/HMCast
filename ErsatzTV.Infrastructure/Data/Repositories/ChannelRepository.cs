using System.Data.Common;
using Dapper;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Infrastructure.Extensions;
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

    public async Task<bool> ExistsByNumber(string number, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Channels
            .AsNoTracking()
            .AnyAsync(c => c.Number == number, cancellationToken);
    }

    public async Task<Option<int>> GetIdByNumber(string number, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        int? id = await dbContext.Channels
            .AsNoTracking()
            .Where(c => c.Number == number)
            .Select(c => (int?)c.Id)
            .FirstOrDefaultAsync(cancellationToken);
        return Optional(id);
    }

    public async Task<Option<Channel>> GetForUpdate(int id, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Channels
            .AsNoTracking()
            .Include(c => c.Artwork)
            .Include(c => c.FallbackSlate)
            .Include(c => c.Playouts)
            .SelectOneAsync(c => c.Id, c => c.Id == id, cancellationToken);
    }

    public async Task<int> Create(Channel channel, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await dbContext.Channels.AddAsync(channel, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return channel.Id;
    }

    public async Task Update(Channel channel, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        Channel existing = await dbContext.Channels
            .Include(c => c.Artwork)
            .Include(c => c.FallbackSlate)
            .SingleOrDefaultAsync(c => c.Id == channel.Id, cancellationToken);

        if (existing is null)
        {
            return;
        }

        dbContext.Entry(existing).CurrentValues.SetValues(channel);

        if (channel.FallbackSlate is not null)
        {
            if (existing.FallbackSlate is null)
            {
                existing.FallbackSlate = new ChannelFallbackSlate
                {
                    ChannelId = existing.Id,
                    Mode = channel.FallbackSlate.Mode,
                    MediaItemId = channel.FallbackSlate.MediaItemId,
                    CollectionId = channel.FallbackSlate.CollectionId,
                    PlaylistId = channel.FallbackSlate.PlaylistId,
                    IsLoop = channel.FallbackSlate.IsLoop
                };
            }
            else
            {
                existing.FallbackSlate.Mode = channel.FallbackSlate.Mode;
                existing.FallbackSlate.MediaItemId = channel.FallbackSlate.MediaItemId;
                existing.FallbackSlate.CollectionId = channel.FallbackSlate.CollectionId;
                existing.FallbackSlate.PlaylistId = channel.FallbackSlate.PlaylistId;
                existing.FallbackSlate.IsLoop = channel.FallbackSlate.IsLoop;
            }
        }

        Artwork incomingLogo = channel.Artwork?.FirstOrDefault(a => a.ArtworkKind == ArtworkKind.Logo);
        Artwork existingLogo = existing.Artwork?.FirstOrDefault(a => a.ArtworkKind == ArtworkKind.Logo);

        if (incomingLogo is null)
        {
            foreach (Artwork artwork in existing.Artwork.Where(a => a.ArtworkKind == ArtworkKind.Logo).ToList())
            {
                existing.Artwork.Remove(artwork);
                dbContext.Artwork.Remove(artwork);
            }
        }
        else if (existingLogo is not null)
        {
            existingLogo.Path = incomingLogo.Path;
            existingLogo.OriginalContentType = incomingLogo.OriginalContentType;
            existingLogo.DateUpdated = incomingLogo.DateUpdated;
        }
        else
        {
            existing.Artwork.Add(
                new Artwork
                {
                    Path = incomingLogo.Path,
                    OriginalContentType = incomingLogo.OriginalContentType,
                    DateAdded = incomingLogo.DateAdded,
                    DateUpdated = incomingLogo.DateUpdated,
                    ArtworkKind = ArtworkKind.Logo
                });
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task Delete(int id, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        Channel channel = await dbContext.Channels.FindAsync([id], cancellationToken);
        if (channel is not null)
        {
            dbContext.Channels.Remove(channel);
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task<Option<Channel>> GetByNumberWithMirror(string number, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Channels
            .AsNoTracking()
            .Include(c => c.MirrorSourceChannel)
            .FirstOrDefaultAsync(c => c.Number == number, cancellationToken)
            .Map(Optional);
    }

    public async Task<Option<Channel>> GetByNumberWithProfile(string number, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Channels
            .AsNoTracking()
            .Include(c => c.FFmpegProfile)
            .ThenInclude(p => p.Resolution)
            .Include(c => c.Artwork)
            .Include(c => c.MirrorSourceChannel)
            .SelectOneAsync(c => c.Number, c => c.Number == number, cancellationToken);
    }

    public async Task<List<string>> GetHiddenChannelNumbers(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Channels
            .AsNoTracking()
            .Where(c => c.ShowInEpg == false)
            .Select(c => c.Number)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<ChannelGuideListEntry>> GetChannelGuideList(CancellationToken cancellationToken)
    {
        const string QUERY = @"select C.Number, C.Name, C.Categories, A.Path as ArtworkPath
                               from Channel C
                               left outer join Artwork A on C.Id = A.ChannelId and A.ArtworkKind = 2
                               where (C.Id in (select ChannelId from Playout) or C.MirrorSourceChannelId in (select ChannelId from Playout)) and C.IsEnabled = 1 and C.ShowInEPG = 1
                               order by CAST(C.Number as double)";

        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await using var reader = (DbDataReader)await dbContext.Connection.ExecuteReaderAsync(QUERY);
        Func<DbDataReader, ChannelGuideListEntry> rowParser = reader.GetRowParser<ChannelGuideListEntry>();

        var result = new List<ChannelGuideListEntry>();
        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(rowParser(reader));
        }

        while (await reader.NextResultAsync(cancellationToken))
        {
        }

        return result;
    }

    public async Task<BroadcastDashboardData> GetBroadcastDashboardData(
        DateTime utcNow,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        int totalChannels = await dbContext.Channels.CountAsync(cancellationToken);
        int activeChannels = await dbContext.Channels.CountAsync(c => c.IsEnabled, cancellationToken);
        int activePlayouts = await dbContext.Playouts.CountAsync(p => p.IsEnabled, cancellationToken);
        int preCacheChannels = await dbContext.Channels.CountAsync(
            c => c.IsEnabled && c.IdleBehavior == ChannelIdleBehavior.PreCache,
            cancellationToken);

        List<TimeSpan> libraryDurations = await dbContext.MediaVersions
            .AsNoTracking()
            .Select(mv => mv.Duration)
            .ToListAsync(cancellationToken);
        double totalLibraryHours = Math.Round(libraryDurations.Sum(d => d.TotalHours), 1);

        List<Channel> channels = await dbContext.Channels
            .AsNoTracking()
            .Include(c => c.Artwork)
            .Include(c => c.Playouts)
            .OrderBy(c => c.SortNumber)
            .ToListAsync(cancellationToken);

        var channelItems = new List<BroadcastDashboardChannelData>();

        foreach (Channel channel in channels)
        {
            List<int> playoutIds = channel.Playouts.Select(p => p.Id).ToList();

            PlayoutItem currentItem = null;
            PlayoutItem nextItem = null;

            if (playoutIds.Count > 0)
            {
                currentItem = await dbContext.PlayoutItems
                    .AsNoTracking()
                    .Include(i => i.MediaItem)
                        .ThenInclude(mi => (mi as Movie).MovieMetadata)
                    .Include(i => i.MediaItem)
                        .ThenInclude(mi => (mi as Episode).EpisodeMetadata)
                    .Include(i => i.MediaItem)
                        .ThenInclude(mi => (mi as Episode).Season.Show.ShowMetadata)
                    .Include(i => i.MediaItem)
                        .ThenInclude(mi => (mi as MusicVideo).MusicVideoMetadata)
                    .Include(i => i.MediaItem)
                        .ThenInclude(mi => (mi as Song).SongMetadata)
                    .Include(i => i.MediaItem)
                        .ThenInclude(mi => (mi as OtherVideo).OtherVideoMetadata)
                    .Where(i => playoutIds.Contains(i.PlayoutId) && i.Start <= utcNow && i.Finish > utcNow)
                    .OrderByDescending(i => i.Start)
                    .FirstOrDefaultAsync(cancellationToken);

                nextItem = await dbContext.PlayoutItems
                    .AsNoTracking()
                    .Include(i => i.MediaItem)
                        .ThenInclude(mi => (mi as Movie).MovieMetadata)
                    .Include(i => i.MediaItem)
                        .ThenInclude(mi => (mi as Episode).EpisodeMetadata)
                    .Include(i => i.MediaItem)
                        .ThenInclude(mi => (mi as Episode).Season.Show.ShowMetadata)
                    .Include(i => i.MediaItem)
                        .ThenInclude(mi => (mi as MusicVideo).MusicVideoMetadata)
                    .Include(i => i.MediaItem)
                        .ThenInclude(mi => (mi as Song).SongMetadata)
                    .Include(i => i.MediaItem)
                        .ThenInclude(mi => (mi as OtherVideo).OtherVideoMetadata)
                    .Where(i => playoutIds.Contains(i.PlayoutId) && i.Start > utcNow)
                    .OrderBy(i => i.Start)
                    .FirstOrDefaultAsync(cancellationToken);
            }

            channelItems.Add(new BroadcastDashboardChannelData(channel, currentItem, nextItem));
        }

        return new BroadcastDashboardData(
            activeChannels,
            totalChannels,
            activePlayouts,
            preCacheChannels,
            totalLibraryHours,
            channelItems);
    }

    public async Task<List<FallbackMediaItemEntry>> GetFallbackMediaItems(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        var result = new List<FallbackMediaItemEntry>();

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
            result.Add(new FallbackMediaItemEntry(v.Id, "OtherVideo", v.Title, null, null, 0, 0, v.Path));
        }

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
            result.Add(new FallbackMediaItemEntry(img.Id, "Image", img.Title, null, null, 0, 0, img.Path));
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
            .ToListAsync(cancellationToken);

        foreach (var m in movies)
        {
            result.Add(new FallbackMediaItemEntry(m.Id, "Movie", m.Title, m.Year, null, 0, 0, m.Path));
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
            .ToListAsync(cancellationToken);

        foreach (var ep in episodes)
        {
            result.Add(
                new FallbackMediaItemEntry(
                    ep.Id,
                    "Episode",
                    ep.Title,
                    null,
                    ep.ShowTitle,
                    ep.SeasonNumber,
                    ep.EpisodeNumber,
                    ep.Path));
        }

        return result;
    }

    public async Task<string> GetPlaylistName(int id, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Playlists
            .AsNoTracking()
            .Where(pl => pl.Id == id)
            .Select(pl => pl.Name)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<string> GetLibraryName(int id, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Libraries
            .AsNoTracking()
            .Where(l => l.Id == id)
            .Select(l => l.Name)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<string> GetCollectionName(int id, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Collections
            .AsNoTracking()
            .Where(c => c.Id == id)
            .Select(c => c.Name)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<string> GetMediaItemTitle(int mediaItemId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        string movieTitle = await dbContext.MovieMetadata
            .Where(mm => mm.MovieId == mediaItemId)
            .Select(mm => mm.Title)
            .FirstOrDefaultAsync(cancellationToken);
        if (!string.IsNullOrWhiteSpace(movieTitle))
        {
            return movieTitle;
        }

        string epTitle = await dbContext.EpisodeMetadata
            .Where(em => em.EpisodeId == mediaItemId)
            .Select(em => em.Title)
            .FirstOrDefaultAsync(cancellationToken);
        if (!string.IsNullOrWhiteSpace(epTitle))
        {
            return epTitle;
        }

        string songTitle = await dbContext.SongMetadata
            .Where(sm => sm.SongId == mediaItemId)
            .Select(sm => sm.Title)
            .FirstOrDefaultAsync(cancellationToken);
        if (!string.IsNullOrWhiteSpace(songTitle))
        {
            return songTitle;
        }

        string otherTitle = await dbContext.OtherVideoMetadata
            .Where(ovm => ovm.OtherVideoId == mediaItemId)
            .Select(ovm => ovm.Title)
            .FirstOrDefaultAsync(cancellationToken);
        if (!string.IsNullOrWhiteSpace(otherTitle))
        {
            return otherTitle;
        }

        return "Mídia";
    }

    public async Task<Option<Channel>> GetWithPlayouts(int id, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Channels
            .AsNoTracking()
            .Include(c => c.Playouts)
            .SelectOneAsync(c => c.Id, c => c.Id == id, cancellationToken);
    }

    public async Task<Option<Channel>> GetByNumberWithPlayouts(string number, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Channels
            .AsNoTracking()
            .Include(c => c.Playouts)
            .SingleOrDefaultAsync(c => c.Number == number, cancellationToken)
            .Map(Optional);
    }

    public async Task<Option<Channel>> GetByNumberWithPlayoutsAndCalendarRules(
        string number,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Channels
            .AsNoTracking()
            .Include(c => c.Playouts)
                .ThenInclude(p => p.CalendarRules)
            .SingleOrDefaultAsync(c => c.Number == number, cancellationToken)
            .Map(Optional);
    }

    public async Task<List<string>> GetMirrorChannelNumbers(int sourceChannelId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Channels
            .AsNoTracking()
            .Where(c => c.MirrorSourceChannelId == sourceChannelId)
            .Select(c => c.Number)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<string>> GetNumbersByIds(IEnumerable<int> ids, CancellationToken cancellationToken)
    {
        var idList = ids.Distinct().ToList();
        if (idList.Count == 0)
        {
            return [];
        }

        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Channels
            .AsNoTracking()
            .Where(c => idList.Contains(c.Id))
            .Select(c => c.Number)
            .ToListAsync(cancellationToken);
    }

    public async Task<Dictionary<int, string>> GetPlaylistNames(
        IEnumerable<int> ids,
        CancellationToken cancellationToken)
    {
        var idList = ids.Distinct().ToList();
        if (idList.Count == 0)
        {
            return new Dictionary<int, string>();
        }

        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Playlists
            .AsNoTracking()
            .Where(pl => idList.Contains(pl.Id))
            .ToDictionaryAsync(pl => pl.Id, pl => pl.Name, cancellationToken);
    }

    public async Task<Dictionary<int, string>> GetLibraryNames(
        IEnumerable<int> ids,
        CancellationToken cancellationToken)
    {
        var idList = ids.Distinct().ToList();
        if (idList.Count == 0)
        {
            return new Dictionary<int, string>();
        }

        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Libraries
            .AsNoTracking()
            .Where(l => idList.Contains(l.Id))
            .ToDictionaryAsync(l => l.Id, l => l.Name, cancellationToken);
    }

    public async Task<Dictionary<int, string>> GetCollectionNames(
        IEnumerable<int> ids,
        CancellationToken cancellationToken)
    {
        var idList = ids.Distinct().ToList();
        if (idList.Count == 0)
        {
            return new Dictionary<int, string>();
        }

        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Collections
            .AsNoTracking()
            .Where(c => idList.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
    }

    public async Task<Option<Channel>> GetForSyncNextPlayout(
        string channelNumber,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Channels
            .AsNoTracking()
            .Include(c => c.Artwork)
            .Include(c => c.FFmpegProfile)
                .ThenInclude(ff => ff.Resolution)
            .Include(c => c.FallbackSlate)
            .Include(c => c.MirrorSourceChannel)
                .ThenInclude(m => m.FallbackSlate)
            .Include(c => c.ScreenLayout)
                .ThenInclude(sl => sl.Elements)
            .SingleOrDefaultAsync(c => c.Number == channelNumber, cancellationToken)
            .Map(Optional);
    }
}
