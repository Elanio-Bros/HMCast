using System.Globalization;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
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
}
