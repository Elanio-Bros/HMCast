using System.Globalization;
using EFCore.BulkExtensions;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Filler;
using ErsatzTV.Core.Domain.Scheduling;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Scheduling;
using ErsatzTV.Infrastructure.Extensions;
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

    public async Task<Option<Playout>> GetFirstByChannelId(int channelId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Playouts
            .AsNoTracking()
            .SelectOneAsync(p => p.ChannelId, p => p.ChannelId == channelId, cancellationToken);
    }

    public async Task<Option<Playout>> GetByIdWithChannel(int playoutId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Playouts
            .AsNoTracking()
            .Include(p => p.Channel)
            .ThenInclude(c => c.Artwork)
            .SingleOrDefaultAsync(p => p.Id == playoutId, cancellationToken)
            .Map(Optional);
    }

    public async Task<List<Playout>> GetPlayoutsForXmltv(string channelNumber, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Playouts
            .AsNoTracking()
            .Filter(pi => pi.Channel.Number == channelNumber)
            .Include(p => p.Items)
            .ThenInclude(i => i.MediaItem)
            .ThenInclude(i => (i as Episode).EpisodeMetadata)
            .ThenInclude(em => em.Guids)
            .Include(p => p.Items)
            .ThenInclude(i => i.MediaItem)
            .ThenInclude(i => (i as Episode).EpisodeMetadata)
            .ThenInclude(em => em.Artwork)
            .Include(p => p.Items)
            .ThenInclude(i => i.MediaItem)
            .ThenInclude(i => (i as Episode).Season)
            .ThenInclude(s => s.Show)
            .ThenInclude(s => s.ShowMetadata)
            .ThenInclude(sm => sm.Artwork)
            .Include(p => p.Items)
            .ThenInclude(i => i.MediaItem)
            .ThenInclude(i => (i as Episode).Season)
            .ThenInclude(s => s.Show)
            .ThenInclude(s => s.ShowMetadata)
            .ThenInclude(sm => sm.Genres)
            .Include(p => p.Items)
            .ThenInclude(i => i.MediaItem)
            .ThenInclude(i => (i as Episode).Season)
            .ThenInclude(s => s.Show)
            .ThenInclude(s => s.ShowMetadata)
            .ThenInclude(sm => sm.Guids)
            .Include(p => p.Items)
            .ThenInclude(i => i.MediaItem)
            .ThenInclude(i => (i as Movie).MovieMetadata)
            .ThenInclude(mm => mm.Artwork)
            .Include(p => p.Items)
            .ThenInclude(i => i.MediaItem)
            .ThenInclude(i => (i as Movie).MovieMetadata)
            .ThenInclude(mm => mm.Genres)
            .Include(p => p.Items)
            .ThenInclude(i => i.MediaItem)
            .ThenInclude(i => (i as Movie).MovieMetadata)
            .ThenInclude(mm => mm.Guids)
            .Include(p => p.Items)
            .ThenInclude(i => i.MediaItem)
            .ThenInclude(i => (i as MusicVideo).MusicVideoMetadata)
            .ThenInclude(mm => mm.Artwork)
            .Include(p => p.Items)
            .ThenInclude(i => i.MediaItem)
            .ThenInclude(i => (i as MusicVideo).MusicVideoMetadata)
            .ThenInclude(mvm => mvm.Genres)
            .Include(p => p.Items)
            .ThenInclude(i => i.MediaItem)
            .ThenInclude(i => (i as MusicVideo).MusicVideoMetadata)
            .ThenInclude(mvm => mvm.Studios)
            .Include(p => p.Items)
            .ThenInclude(i => i.MediaItem)
            .ThenInclude(i => (i as MusicVideo).MusicVideoMetadata)
            .ThenInclude(mvm => mvm.Directors)
            .Include(p => p.Items)
            .ThenInclude(i => i.MediaItem)
            .ThenInclude(i => (i as MusicVideo).MusicVideoMetadata)
            .ThenInclude(mvm => mvm.Artists)
            .Include(p => p.Items)
            .ThenInclude(i => i.MediaItem)
            .ThenInclude(i => (i as MusicVideo).Artist)
            .ThenInclude(a => a.ArtistMetadata)
            .ThenInclude(am => am.Genres)
            .Include(p => p.Items)
            .ThenInclude(i => i.MediaItem)
            .ThenInclude(i => (i as OtherVideo).OtherVideoMetadata)
            .ThenInclude(vm => vm.Artwork)
            .Include(p => p.Items)
            .ThenInclude(i => i.MediaItem)
            .ThenInclude(i => (i as RemoteStream).RemoteStreamMetadata)
            .ThenInclude(vm => vm.Artwork)
            .Include(p => p.Items)
            .ThenInclude(i => i.MediaItem)
            .ThenInclude(i => (i as Song).SongMetadata)
            .ThenInclude(vm => vm.Artwork)
            .Include(p => p.Items)
            .ThenInclude(i => i.MediaItem)
            .ThenInclude(i => (i as Song).SongMetadata)
            .ThenInclude(sm => sm.Genres)
            .Include(p => p.Items)
            .ThenInclude(i => i.MediaItem)
            .ThenInclude(i => (i as Song).SongMetadata)
            .ThenInclude(sm => sm.Studios)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);
    }

    public async Task<List<Playout>> GetPlayoutsForFramerate(string channelNumber, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Playouts
            .AsNoTracking()
            .Include(p => p.Items)
            .ThenInclude(pi => pi.MediaItem)
            .ThenInclude(mi => (mi as Movie).MediaVersions)
            .Include(p => p.Items)
            .ThenInclude(pi => pi.MediaItem)
            .ThenInclude(mi => (mi as Episode).MediaVersions)
            .Include(p => p.Items)
            .ThenInclude(pi => pi.MediaItem)
            .ThenInclude(mi => (mi as Song).MediaVersions)
            .Include(p => p.Items)
            .ThenInclude(pi => pi.MediaItem)
            .ThenInclude(mi => (mi as MusicVideo).MediaVersions)
            .Include(p => p.Items)
            .ThenInclude(pi => pi.MediaItem)
            .ThenInclude(mi => (mi as OtherVideo).MediaVersions)
            .Include(p => p.Items)
            .ThenInclude(pi => pi.MediaItem)
            .ThenInclude(mi => (mi as Image).MediaVersions)
            .Include(p => p.Items)
            .ThenInclude(pi => pi.MediaItem)
            .ThenInclude(mi => (mi as RemoteStream).MediaVersions)
            .Filter(p => p.Channel.Number == channelNumber)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<Playout>> GetPlayoutsByChannelIdForTimeline(int channelId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Playouts
            .AsNoTracking()
            .Include(p => p.CalendarRules)
            .Include(p => p.ProgramSchedule)
            .Where(p => p.ChannelId == channelId)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<PlayoutItem>> GetPlayoutItemsInWindow(
        List<int> playoutIds,
        DateTime fromUtc,
        DateTime toUtc,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.PlayoutItems
            .AsNoTracking()
            .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Episode).EpisodeMetadata)
            .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Episode).Season.Show.ShowMetadata)
            .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Episode).Season.SeasonMetadata)
            .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Movie).MovieMetadata)
            .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as MusicVideo).MusicVideoMetadata)
            .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as MusicVideo).Artist.ArtistMetadata)
            .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as OtherVideo).OtherVideoMetadata)
            .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Song).SongMetadata)
            .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Image).ImageMetadata)
            .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as RemoteStream).RemoteStreamMetadata)
            .Where(i => playoutIds.Contains(i.PlayoutId))
            .Where(i => i.Start < toUtc && i.Finish > fromUtc)
            .OrderBy(i => i.Start)
            .ToListAsync(cancellationToken);
    }

    public async Task<DateTime?> GetMaxPlayoutItemFinishUtc(
        List<int> playoutIds,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.PlayoutItems
            .Where(i => playoutIds.Contains(i.PlayoutId))
            .MaxAsync(i => (DateTime?)i.Finish, cancellationToken);
    }

    public async Task<List<Playout>> GetEnabledPlayoutsByChannelNumber(
        string channelNumber,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Playouts
            .AsNoTracking()
            .Where(p => p.Channel.Number == channelNumber && p.IsEnabled)
            .Include(p => p.CalendarRules)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<PlayoutItem>> GetPlayoutItems(int playoutId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.PlayoutItems
            .AsNoTracking()
            .Where(pi => pi.PlayoutId == playoutId)
            .ToListAsync(cancellationToken);
    }

    public async Task<Option<PlayoutItem>> GetPlayoutItemForNextPlayout(
        int playoutItemId,
        string channelNumber,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.PlayoutItems
            .AsNoTracking()
            .Where(i => i.Id == playoutItemId && i.Playout.Channel.Number == channelNumber)
            .IncludeForNextPlayout()
            .AsSplitQuery()
            .SingleOrDefaultAsync(cancellationToken)
            .Map(Optional);
    }

    public async Task<Option<PlayoutItem>> GetPlayoutItemForMusicVideoCredits(
        int playoutItemId,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.PlayoutItems
            .AsNoTracking()
            .Include(pi => pi.MediaItem)
            .ThenInclude(mi => (mi as MusicVideo).MusicVideoMetadata)
            .ThenInclude(mvm => mvm.Subtitles)
            .Include(i => i.MediaItem)
            .ThenInclude(mi => (mi as MusicVideo).MusicVideoMetadata)
            .ThenInclude(mvm => mvm.Artists)
            .Include(i => i.MediaItem)
            .ThenInclude(mi => (mi as MusicVideo).MusicVideoMetadata)
            .ThenInclude(mvm => mvm.Studios)
            .Include(i => i.MediaItem)
            .ThenInclude(mi => (mi as MusicVideo).MusicVideoMetadata)
            .ThenInclude(mvm => mvm.Directors)
            .Include(i => i.MediaItem)
            .ThenInclude(mi => (mi as MusicVideo).MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(i => i.MediaItem)
            .ThenInclude(mi => (mi as MusicVideo).MediaVersions)
            .ThenInclude(mv => mv.Streams)
            .Include(i => i.MediaItem)
            .ThenInclude(mi => (mi as MusicVideo).Artist)
            .ThenInclude(mv => mv.ArtistMetadata)
            .Include(pi => pi.Playout)
            .ThenInclude(p => p.Channel)
            .ThenInclude(c => c.FFmpegProfile)
            .ThenInclude(ff => ff.Resolution)
            .SingleOrDefaultAsync(pi => pi.Id == playoutItemId, cancellationToken)
            .Map(Optional);
    }

    public async Task<List<(DateTime Start, DateTime Finish)>> GetPlayoutItemTimes(
        int playoutId,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var items = await dbContext.PlayoutItems
            .AsNoTracking()
            .Where(pi => pi.PlayoutId == playoutId)
            .OrderBy(pi => pi.Start)
            .Select(pi => new { pi.Start, pi.Finish })
            .ToListAsync(cancellationToken);

        return items.Select(i => (i.Start, i.Finish)).ToList();
    }

    public async Task<Option<Channel>> GetChannelByPlayoutId(int playoutId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Channels
            .AsNoTracking()
            .Where(c => c.Playouts.Any(p => p.Id == playoutId))
            .FirstOrDefaultAsync(cancellationToken)
            .Map(Optional);
    }

    public async Task<FuturePlayoutItemsPage> GetFuturePlayoutItems(
        int playoutId,
        bool showFiller,
        DateTime utcNow,
        int pageNum,
        int pageSize,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        var items = dbContext.PlayoutItems
            .AsNoTracking()
            .Filter(i => i.PlayoutId == playoutId)
            .Filter(i => i.Finish >= utcNow)
            .Filter(i => showFiller || i.FillerKind == FillerKind.None)
            .Select(i => new { i.Id, Type = "Item", i.Start, i.Finish });

        var gaps = dbContext.PlayoutGaps
            .AsNoTracking()
            .Filter(g => g.PlayoutId == playoutId)
            .Filter(g => g.Finish >= utcNow)
            .Select(g => new { g.Id, Type = "Gap", g.Start, g.Finish });

        var combined = items.Concat(gaps);
        int totalCount = await combined.CountAsync(cancellationToken);

        var pageOfCombined = await combined
            .OrderBy(c => c.Start)
            .Skip(pageNum * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var itemIds = pageOfCombined.Where(i => i.Type == "Item").Select(i => i.Id).ToList();
        var gapIds = pageOfCombined.Where(i => i.Type == "Gap").Select(i => i.Id).ToList();

        List<PlayoutItem> playoutItems = itemIds.Count > 0
            ? await dbContext.PlayoutItems
                .AsNoTracking()
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Movie).MovieMetadata)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Movie).MediaVersions)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as MusicVideo).MusicVideoMetadata)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as MusicVideo).MediaVersions)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as MusicVideo).Artist)
                .ThenInclude(mm => mm.ArtistMetadata)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Episode).EpisodeMetadata)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Episode).MediaVersions)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Episode).Season)
                .ThenInclude(s => s.SeasonMetadata)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Episode).Season.Show)
                .ThenInclude(s => s.ShowMetadata)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as OtherVideo).OtherVideoMetadata)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as OtherVideo).MediaVersions)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Song).SongMetadata)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Song).MediaVersions)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Image).ImageMetadata)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Image).MediaVersions)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as RemoteStream).RemoteStreamMetadata)
                .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as RemoteStream).MediaVersions)
                .Where(i => itemIds.Contains(i.Id))
                .ToListAsync(cancellationToken)
            : [];

        List<PlayoutGap> playoutGaps = gapIds.Count > 0
            ? await dbContext.PlayoutGaps
                .AsNoTracking()
                .Where(g => gapIds.Contains(g.Id))
                .ToListAsync(cancellationToken)
            : [];

        List<FuturePlayoutItemEntry> entries = pageOfCombined.Select(c =>
            c.Type == "Item"
                ? new FuturePlayoutItemEntry(playoutItems.Single(i => i.Id == c.Id), null)
                : new FuturePlayoutItemEntry(null, playoutGaps.Single(g => g.Id == c.Id)))
            .ToList();

        return new FuturePlayoutItemsPage(totalCount, entries);
    }

    public async Task<(int Count, List<Playout> Items)> GetPaged(
        string query,
        int pageNum,
        int pageSize,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        int count = await dbContext.Playouts.CountAsync(cancellationToken);

        IQueryable<Playout> dbQuery = dbContext.Playouts
            .AsNoTracking()
            .Include(p => p.Channel)
            .Include(p => p.ProgramSchedule)
            .Include(p => p.BuildStatus)
            .Include(p => p.CalendarRules)
            .Filter(p => p.Channel != null);

        if (!string.IsNullOrWhiteSpace(query))
        {
            dbQuery = dbQuery.Where(p => EF.Functions.Like(p.Channel.Name, $"%{query}%"));
        }

        List<Playout> items = await dbQuery
            .OrderBy(p => p.Channel.SortNumber)
            .Skip(pageNum * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (count, items);
    }

    public async Task<List<ProgramScheduleAlternate>> GetAlternateSchedules(
        int playoutId,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.ProgramScheduleAlternates
            .AsNoTracking()
            .Filter(psa => psa.PlayoutId == playoutId)
            .Include(psa => psa.ProgramSchedule)
            .ToListAsync(cancellationToken);
    }

    public async Task<Option<ProgramSchedule>> GetDefaultProgramSchedule(
        int playoutId,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Playouts
            .AsNoTracking()
            .Include(p => p.ProgramSchedule)
            .SelectOneAsync(p => p.Id, p => p.Id == playoutId, cancellationToken)
            .MapT(p => p.ProgramSchedule);
    }

    public async Task<Option<Playout>> GetByIdWithChannelAndSchedule(
        int playoutId,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Playouts
            .AsNoTracking()
            .Include(p => p.ProgramSchedule)
            .Include(p => p.Channel)
            .SelectOneAsync(p => p.Id, p => p.Id == playoutId, cancellationToken);
    }

    public async Task<Option<int>> GetIdByChannelNumber(string channelNumber, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Playouts
            .AsNoTracking()
            .Filter(p => p.Channel.Number == channelNumber)
            .Map(p => p.Id)
            .ToListAsync(cancellationToken)
            .Map(list => list.HeadOrNone());
    }

    public async Task<int> GetWarningsCount(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.PlayoutBuildStatus
            .CountAsync(bs => !bs.Success, cancellationToken);
    }

    public async Task<Option<Playout>> GetByIdWithChannelAndCalendarRules(
        int playoutId,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Playouts
            .Include(p => p.Channel)
            .Include(p => p.CalendarRules)
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == playoutId, cancellationToken)
            .Map(Optional);
    }

    public async Task<List<Playout>> GetActivePlayoutsByChannelId(
        int channelId,
        int? excludePlayoutId,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        IQueryable<Playout> query = dbContext.Playouts
            .AsNoTracking()
            .Include(p => p.ProgramSchedule)
            .Include(p => p.CalendarRules)
            .Where(p => p.ChannelId == channelId && p.IsEnabled && p.CompletedAt == null);

        if (excludePlayoutId.HasValue)
        {
            query = query.Where(p => p.Id != excludePlayoutId.Value);
        }

        return await query.ToListAsync(cancellationToken);
    }

    public async Task<List<int>> GetEnabledSiblingPlayoutIds(
        int channelId,
        int excludePlayoutId,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Playouts
            .AsNoTracking()
            .Where(p => p.ChannelId == channelId && p.Id != excludePlayoutId && p.IsEnabled)
            .Select(p => p.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<int> Create(Playout playout, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await dbContext.Playouts.AddAsync(playout, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return playout.Id;
    }

    public async Task Delete(int playoutId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        Playout playout = await dbContext.Playouts
            .SingleOrDefaultAsync(p => p.Id == playoutId, cancellationToken);
        if (playout is not null)
        {
            dbContext.Playouts.Remove(playout);
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task<bool> UpdateScheduleFile(
        int playoutId,
        string scheduleFile,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        Playout playout = await dbContext.Playouts
            .SingleOrDefaultAsync(p => p.Id == playoutId, cancellationToken);
        if (playout is null)
        {
            return false;
        }

        playout.ScheduleFile = scheduleFile;
        return await dbContext.SaveChangesAsync(cancellationToken) > 0;
    }

    public async Task UpdateDailyRebuildTime(
        int playoutId,
        TimeSpan? dailyRebuildTime,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        Playout playout = await dbContext.Playouts
            .SingleOrDefaultAsync(p => p.Id == playoutId, cancellationToken);
        if (playout is not null)
        {
            playout.DailyRebuildTime = dailyRebuildTime;
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task<Option<Playout>> GetByChannelNumberWithChannelAndItems(
        string channelNumber,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Playouts
            .AsNoTracking()
            .Include(p => p.Channel)
            .Include(p => p.Items)
            .SelectOneAsync(p => p.Channel.Number, p => p.Channel.Number == channelNumber, cancellationToken);
    }

    public async Task UpdateOnDemandCheckpoint(
        int playoutId,
        DateTimeOffset checkpoint,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        Playout playout = await dbContext.Playouts
            .SingleOrDefaultAsync(p => p.Id == playoutId, cancellationToken);
        if (playout is not null)
        {
            playout.OnDemandCheckpoint = checkpoint;
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task<Option<Playout>> GetByIdForUpdateEnabledStatus(
        int playoutId,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Playouts
            .AsNoTracking()
            .Include(p => p.CalendarRules)
            .Include(p => p.ProgramSchedule)
            .Include(p => p.Channel)
            .FirstOrDefaultAsync(p => p.Id == playoutId, cancellationToken)
            .Map(Optional);
    }

    public async Task UpdateIsEnabled(int playoutId, bool isEnabled, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        Playout playout = await dbContext.Playouts
            .SingleOrDefaultAsync(p => p.Id == playoutId, cancellationToken);
        if (playout is not null)
        {
            playout.IsEnabled = isEnabled;
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task<Option<Playout>> GetByIdWithCalendarRulesAndSchedule(
        int playoutId,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Playouts
            .AsNoTracking()
            .Include(p => p.CalendarRules)
            .Include(p => p.ProgramSchedule)
            .FirstOrDefaultAsync(p => p.Id == playoutId, cancellationToken)
            .Map(Optional);
    }

    public async Task ClearPlayoutDataForChannelChange(int playoutId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await dbContext.PlayoutItems
            .Where(pi => pi.PlayoutId == playoutId)
            .ExecuteDeleteAsync(cancellationToken);

        await dbContext.PlayoutGaps
            .Where(pg => pg.PlayoutId == playoutId)
            .ExecuteDeleteAsync(cancellationToken);

        await dbContext.PlayoutProgramScheduleItemAnchors
            .Where(a => a.PlayoutId == playoutId)
            .ExecuteDeleteAsync(cancellationToken);

        await dbContext.PlayoutHistory
            .Where(ph => ph.PlayoutId == playoutId)
            .ExecuteDeleteAsync(cancellationToken);

        await dbContext.PlayoutBuildStatus
            .Where(pb => pb.PlayoutId == playoutId)
            .ExecuteDeleteAsync(cancellationToken);
    }

    public async Task UpdateUniversalPlayout(
        Playout playout,
        List<PlayoutCalendarRule> calendarRules,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        Playout existing = await dbContext.Playouts
            .Include(p => p.CalendarRules)
            .FirstOrDefaultAsync(p => p.Id == playout.Id, cancellationToken);

        if (existing is null)
        {
            return;
        }

        existing.Anchor = playout.Anchor;
        existing.OnDemandCheckpoint = playout.OnDemandCheckpoint;
        existing.ChannelId = playout.ChannelId;
        existing.ScheduleKind = playout.ScheduleKind;
        existing.ProgramScheduleId = playout.ProgramScheduleId;
        existing.SourceKind = playout.SourceKind;
        existing.SourceId = playout.SourceId;
        existing.ScheduleFile = playout.ScheduleFile;
        existing.DeliveryMode = playout.DeliveryMode;
        existing.PlaybackOrder = playout.PlaybackOrder;
        existing.WindowEndBehavior = playout.WindowEndBehavior;
        existing.FolderLibraryId = playout.FolderLibraryId;
        existing.Folder = playout.Folder;
        existing.DailyStartTime = playout.DailyStartTime;
        existing.DailyEndTime = playout.DailyEndTime;
        existing.DailyRebuildTime = playout.DailyRebuildTime;
        existing.CompletedAt = playout.CompletedAt;
        existing.DaysToBuild = playout.DaysToBuild;
        existing.ScreenLayoutId = playout.ScreenLayoutId;
        existing.CalendarMode = playout.CalendarMode;
        existing.IsEnabled = playout.IsEnabled;

        dbContext.PlayoutCalendarRules.RemoveRange(existing.CalendarRules);
        existing.CalendarRules = calendarRules;

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<Option<Playout>> GetByIdWithScheduleAndAlternates(
        int playoutId,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Playouts
            .AsNoTracking()
            .Include(p => p.ProgramSchedule)
            .Include(p => p.ProgramScheduleAlternates)
            .ThenInclude(p => p.ProgramSchedule)
            .SelectOneAsync(p => p.Id, p => p.Id == playoutId, cancellationToken);
    }

    public async Task<Option<PlayoutItem>> GetLastPlayoutItem(int playoutId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.PlayoutItems
            .AsNoTracking()
            .Filter(pi => pi.PlayoutId == playoutId)
            .OrderByDescending(pi => pi.Start)
            .FirstOrDefaultAsync(cancellationToken)
            .Map(Optional);
    }

    public async Task ReplaceAlternateSchedules(
        int playoutId,
        int programScheduleId,
        List<ProgramScheduleAlternate> toAdd,
        List<ProgramScheduleAlternate> toUpdate,
        List<int> toRemoveIds,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        Playout playout = await dbContext.Playouts
            .Include(p => p.ProgramScheduleAlternates)
            .SingleOrDefaultAsync(p => p.Id == playoutId, cancellationToken);

        if (playout is null)
        {
            return;
        }

        if (toRemoveIds.Count > 0)
        {
            playout.ProgramScheduleAlternates.RemoveAll(a => toRemoveIds.Contains(a.Id));
        }

        foreach (ProgramScheduleAlternate add in toAdd)
        {
            playout.ProgramScheduleAlternates.Add(add);
        }

        foreach (ProgramScheduleAlternate update in toUpdate)
        {
            ProgramScheduleAlternate ex = playout.ProgramScheduleAlternates.FirstOrDefault(a => a.Id == update.Id);
            if (ex is not null)
            {
                ex.Index = update.Index;
                ex.ProgramScheduleId = update.ProgramScheduleId;
                ex.DaysOfWeek = update.DaysOfWeek;
                ex.DaysOfMonth = update.DaysOfMonth;
                ex.MonthsOfYear = update.MonthsOfYear;
                ex.LimitToDateRange = update.LimitToDateRange;
                ex.StartMonth = update.StartMonth;
                ex.StartDay = update.StartDay;
                ex.StartYear = update.StartYear;
                ex.EndMonth = update.EndMonth;
                ex.EndDay = update.EndDay;
                ex.EndYear = update.EndYear;
                ex.SpecificDates = update.SpecificDates;
            }
        }

        if (playout.ProgramScheduleId != programScheduleId)
        {
            playout.ProgramScheduleId = programScheduleId;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<List<Playout>> GetAll(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Playouts
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }

    public async Task<Option<PlayoutBuildInfo>> GetBuildInfo(int playoutId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Playouts
            .AsNoTracking()
            .Where(p => p.Id == playoutId)
            .Select(p => new PlayoutBuildInfo(p.CompletedAt, p.Channel.Number, p.ChannelId))
            .FirstOrDefaultAsync(cancellationToken)
            .Map(Optional);
    }

    public async Task<Option<Playout>> GetPlayoutForBuild(int playoutId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        Option<Playout> maybePlayout = await dbContext.Playouts
            .Include(p => p.Anchor)
            .Include(p => p.CalendarRules)
            .SelectOneAsync(p => p.Id, p => p.Id == playoutId, cancellationToken);

        foreach (Playout playout in maybePlayout)
        {
            if (playout.ScheduleKind == PlayoutScheduleKind.Classic)
            {
                await dbContext.Entry(playout)
                    .Collection(p => p.FillGroupIndices)
                    .LoadAsync(cancellationToken);

                foreach (PlayoutScheduleItemFillGroupIndex fillGroupIndex in playout.FillGroupIndices)
                {
                    await dbContext.Entry(fillGroupIndex)
                        .Reference(fgi => fgi.EnumeratorState)
                        .LoadAsync(cancellationToken);
                }

                await dbContext.Entry(playout)
                    .Collection(p => p.ProgramScheduleAnchors)
                    .LoadAsync(cancellationToken);

                foreach (PlayoutProgramScheduleAnchor anchor in playout.ProgramScheduleAnchors)
                {
                    await dbContext.Entry(anchor)
                        .Reference(a => a.EnumeratorState)
                        .LoadAsync(cancellationToken);
                }
            }
        }

        return maybePlayout;
    }

    public async Task<PlayoutReferenceData> GetReferenceData(int playoutId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        Channel channel = await dbContext.Channels
            .AsNoTracking()
            .Where(c => c.Playouts.Any(p => p.Id == playoutId))
            .FirstOrDefaultAsync(cancellationToken);

        TimeSpan maxPlayoutOffset = TimeSpan.Zero;
        List<Channel> mirrorChannels = await dbContext.Channels
            .AsNoTracking()
            .Where(c => c.MirrorSourceChannelId == channel.Id)
            .ToListAsync(cancellationToken);
        foreach (Channel mirrorChannel in mirrorChannels)
        {
            TimeSpan offset = mirrorChannel.PlayoutOffset ?? TimeSpan.Zero;
            if (offset > maxPlayoutOffset)
            {
                maxPlayoutOffset = offset;
            }
        }

        List<PlayoutItem> existingItems = await dbContext.PlayoutItems
            .AsNoTracking()
            .Where(pi => pi.PlayoutId == playoutId)
            .OrderBy(pi => pi.Finish)
            .ToListAsync(cancellationToken);

        ProgramSchedule programSchedule = await dbContext.ProgramSchedules
            .AsNoTracking()
            .Where(ps => ps.Playouts.Any(p => p.Id == playoutId))
            .Include(ps => ps.Items)
            .ThenInclude(psi => psi.Collection)
            .Include(ps => ps.Items)
            .ThenInclude(psi => psi.MediaItem)
            .Include(ps => ps.Items)
            .ThenInclude(psi => psi.Commercials)
            .ThenInclude(c => c.CommercialPreset)
            .ThenInclude(cp => cp.Collection)
            .Include(ps => ps.Items)
            .ThenInclude(psi => psi.Commercials)
            .ThenInclude(c => c.CommercialPreset)
            .ThenInclude(cp => cp.MediaItem)
            .FirstOrDefaultAsync(cancellationToken);

        List<ProgramScheduleAlternate> programScheduleAlternates = await dbContext.ProgramScheduleAlternates
            .AsNoTracking()
            .Where(pt => pt.PlayoutId == playoutId)
            .Include(a => a.ProgramSchedule)
            .ThenInclude(ps => ps.Items)
            .ThenInclude(psi => psi.Collection)
            .Include(a => a.ProgramSchedule)
            .ThenInclude(ps => ps.Items)
            .ThenInclude(psi => psi.MediaItem)
            .Include(a => a.ProgramSchedule)
            .ThenInclude(ps => ps.Items)
            .ThenInclude(psi => psi.Commercials)
            .ThenInclude(c => c.CommercialPreset)
            .ThenInclude(cp => cp.Collection)
            .Include(a => a.ProgramSchedule)
            .ThenInclude(ps => ps.Items)
            .ThenInclude(psi => psi.Commercials)
            .ThenInclude(c => c.CommercialPreset)
            .ThenInclude(cp => cp.MediaItem)
            .ToListAsync(cancellationToken);

        List<PlayoutHistory> playoutHistory = await dbContext.PlayoutHistory
            .AsNoTracking()
            .Where(h => h.PlayoutId == playoutId)
            .ToListAsync(cancellationToken);

        List<Playout> channelPlayouts = await dbContext.Playouts
            .AsNoTracking()
            .Where(p => p.ChannelId == channel.Id)
            .Include(p => p.CalendarRules)
            .Include(p => p.ProgramSchedule)
            .ToListAsync(cancellationToken);

        return new PlayoutReferenceData(
            channel,
            existingItems,
            programSchedule,
            programScheduleAlternates,
            playoutHistory,
            maxPlayoutOffset,
            channelPlayouts);
    }

    public async Task ClearBuildStatus(int playoutId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await dbContext.PlayoutBuildStatus
            .Where(pbs => pbs.PlayoutId == playoutId)
            .ExecuteDeleteAsync(cancellationToken);
    }

    public async Task AddBuildStatus(PlayoutBuildStatus buildStatus, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await dbContext.PlayoutBuildStatus.AddAsync(buildStatus, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<int> ApplyBuildResult(
        Playout playout,
        PlayoutBuildResult result,
        TimeSpan maxPlayoutOffset,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var changeCount = 0;

        if (result.ClearItems)
        {
            changeCount += await dbContext.PlayoutItems
                .Where(pi => pi.PlayoutId == playout.Id)
                .ExecuteDeleteAsync(cancellationToken);
        }

        foreach (DateTimeOffset removeBefore in result.RemoveBefore)
        {
            changeCount += await dbContext.PlayoutItems
                .Where(pi => pi.PlayoutId == playout.Id)
                .Where(pi => pi.Finish < removeBefore.UtcDateTime - maxPlayoutOffset)
                .ExecuteDeleteAsync(cancellationToken);
        }

        foreach (DateTimeOffset removeAfter in result.RemoveAfter)
        {
            changeCount += await dbContext.PlayoutItems
                .Where(pi => pi.PlayoutId == playout.Id)
                .Where(pi => pi.Start >= removeAfter.UtcDateTime)
                .ExecuteDeleteAsync(cancellationToken);
        }

        if (result.ItemsToRemove.Count > 0)
        {
            changeCount += await dbContext.PlayoutItems
                .Where(pi => result.ItemsToRemove.Contains(pi.Id))
                .ExecuteDeleteAsync(cancellationToken);
        }

        if (result.AddedItems.Count > 0)
        {
            changeCount += 1;
            await dbContext.BulkInsertAsync(result.AddedItems, cancellationToken: cancellationToken);
        }

        if (result.HistoryToRemove.Count > 0)
        {
            changeCount += await dbContext.PlayoutHistory
                .Where(ph => result.HistoryToRemove.Contains(ph.Id))
                .ExecuteDeleteAsync(cancellationToken);
        }

        if (result.AddedHistory.Count > 0)
        {
            changeCount += 1;
            await dbContext.BulkInsertAsync(result.AddedHistory, cancellationToken: cancellationToken);
        }

        dbContext.Playouts.Attach(playout);
        dbContext.Entry(playout).Property(p => p.CompletedAt).IsModified = true;
        dbContext.Entry(playout).Property(p => p.OnDemandCheckpoint).IsModified = true;

        changeCount += await dbContext.SaveChangesAsync(cancellationToken);
        return changeCount;
    }

    public async Task<List<Playout>> GetEnabledPlayoutsForNextPlayout(
        string channelNumber,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Playouts
            .AsNoTracking()
            .Where(p => p.Channel.Number == channelNumber)
            .Where(p => p.IsEnabled)
            .Include(p => p.CalendarRules)
            .Include(p => p.ScreenLayout)
                .ThenInclude(sl => sl.Elements)
            .Include(p => p.ProgramSchedule)
                .ThenInclude(ps => ps.Items)
                    .ThenInclude(psi => psi.ScreenLayout)
                        .ThenInclude(sl => sl.Elements)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<PlayoutItem>> GetPlayoutItemsForNextPlayoutByChannel(
        string channelNumber,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.PlayoutItems
            .AsNoTracking()
            .Where(i => i.Playout.Channel.Number == channelNumber)
            .Where(i => i.Playout.IsEnabled)
            .IncludeForNextPlayout()
            .AsSplitQuery()
            .ToListAsync(cancellationToken);
    }

    public async Task<int> GetDaysToBuildByChannelNumber(string channelNumber, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Playouts
            .AsNoTracking()
            .Where(p => p.Channel.Number == channelNumber)
            .Select(p => p.DaysToBuild)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task ErasePlayoutHistory(int playoutId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        Option<Playout> maybePlayout = await dbContext.Playouts
            .Filter(p => p.ScheduleKind == PlayoutScheduleKind.Sequential ||
                         p.ScheduleKind == PlayoutScheduleKind.Scripted ||
                         p.ScheduleKind == PlayoutScheduleKind.Classic)
            .SelectOneAsync(p => p.Id, p => p.Id == playoutId, cancellationToken);

        foreach (Playout playout in maybePlayout)
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

            int nextSeed = new Random().Next();
            playout.Seed = nextSeed;

            // this deletes the owned PlayoutAnchor
            playout.Anchor = null;

            playout.OnDemandCheckpoint = null;

            await dbContext.SaveChangesAsync(cancellationToken);

            await dbContext.PlayoutItems
                .Where(pi => pi.PlayoutId == playout.Id)
                .ExecuteDeleteAsync(cancellationToken);

            await dbContext.PlayoutHistory
                .Where(ph => ph.PlayoutId == playout.Id)
                .ExecuteDeleteAsync(cancellationToken);

            await dbContext.PlayoutProgramScheduleItemAnchors
                .Where(a => a.PlayoutId == playout.Id)
                .ExecuteDeleteAsync(cancellationToken);

            await dbContext.PlayoutGaps
                .Where(pg => pg.PlayoutId == playout.Id)
                .ExecuteDeleteAsync(cancellationToken);

            await dbContext.PlayoutBuildStatus
                .Where(pb => pb.PlayoutId == playout.Id)
                .ExecuteDeleteAsync(cancellationToken);

            await transaction.CommitAsync(cancellationToken);
        }
    }

    public async Task ErasePlayoutItems(int playoutId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        Option<Playout> maybePlayout = await dbContext.Playouts
            .TagWithCallSite()
            .AsNoTracking()
            .Filter(p => p.ScheduleKind == PlayoutScheduleKind.Sequential ||
                         p.ScheduleKind == PlayoutScheduleKind.Scripted)
            .SingleOrDefaultAsync(p => p.Id == playoutId, cancellationToken);

        foreach (Playout playout in maybePlayout)
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

            // find the earliest item that finishes after "now"
            Option<PlayoutItem> maybeFirstItem = await dbContext.PlayoutItems
                .TagWithCallSite()
                .AsNoTracking()
                .Where(pi => pi.PlayoutId == playout.Id)
                .Where(pi => pi.Finish > DateTime.UtcNow)
                .OrderBy(i => i.Start)
                .FirstOrDefaultAsync(cancellationToken);

            foreach (PlayoutItem firstItem in maybeFirstItem)
            {
                // delete all history starting with that item
                // importantly, do NOT delete earlier history
                await dbContext.PlayoutHistory
                    .Where(ph => ph.PlayoutId == playout.Id)
                    .Where(ph => ph.When >= firstItem.Start)
                    .ExecuteDeleteAsync(cancellationToken);
            }

            await dbContext.PlayoutItems
                .Where(pi => pi.PlayoutId == playout.Id)
                .ExecuteDeleteAsync(cancellationToken);

            await dbContext.PlayoutGaps
                .Where(pg => pg.PlayoutId == playout.Id)
                .ExecuteDeleteAsync(cancellationToken);

            await dbContext.PlayoutBuildStatus
                .Where(pb => pb.PlayoutId == playout.Id)
                .ExecuteDeleteAsync(cancellationToken);

            await transaction.CommitAsync(cancellationToken);
        }
    }
}
