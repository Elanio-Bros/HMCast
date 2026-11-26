using Dapper;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Infrastructure.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ErsatzTV.Infrastructure.Data.Repositories;

public class TroubleshootingRepository(IDbContextFactory<TvContext> dbContextFactory) : ITroubleshootingRepository
{
    public async Task<Option<MediaItem>> GetMediaItemForTroubleshooting(
        int mediaItemId,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.MediaItems
            .AsNoTracking()
            .Include(mi => mi.LibraryPath)
            .ThenInclude(mi => mi.Library)
            .Include(mi => (mi as Episode).EpisodeMetadata)
            .ThenInclude(em => em.Subtitles)
            .Include(mi => (mi as Episode).MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(mi => (mi as Episode).MediaVersions)
            .ThenInclude(mv => mv.Streams)
            .Include(mi => (mi as Episode).Season)
            .ThenInclude(s => s.Show)
            .ThenInclude(s => s.ShowMetadata)
            .Include(mi => (mi as Movie).MovieMetadata)
            .ThenInclude(mm => mm.Subtitles)
            .Include(mi => (mi as Movie).MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(mi => (mi as Movie).MediaVersions)
            .ThenInclude(mv => mv.Streams)
            .Include(mi => (mi as MusicVideo).MusicVideoMetadata)
            .ThenInclude(mvm => mvm.Subtitles)
            .Include(mi => (mi as MusicVideo).MusicVideoMetadata)
            .ThenInclude(mvm => mvm.Artists)
            .Include(mi => (mi as MusicVideo).MusicVideoMetadata)
            .ThenInclude(mvm => mvm.Studios)
            .Include(mi => (mi as MusicVideo).MusicVideoMetadata)
            .ThenInclude(mvm => mvm.Directors)
            .Include(mi => (mi as MusicVideo).MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(mi => (mi as MusicVideo).MediaVersions)
            .ThenInclude(mv => mv.Streams)
            .Include(mi => (mi as MusicVideo).Artist)
            .ThenInclude(mv => mv.ArtistMetadata)
            .Include(mi => (mi as OtherVideo).OtherVideoMetadata)
            .ThenInclude(ovm => ovm.Subtitles)
            .Include(mi => (mi as OtherVideo).MediaVersions)
            .ThenInclude(ov => ov.MediaFiles)
            .Include(mi => (mi as OtherVideo).MediaVersions)
            .ThenInclude(ov => ov.Streams)
            .Include(mi => (mi as Song).MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(mi => (mi as Song).MediaVersions)
            .ThenInclude(mv => mv.Streams)
            .Include(mi => (mi as Song).SongMetadata)
            .ThenInclude(sm => sm.Artwork)
            .Include(mi => (mi as Image).MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(mi => (mi as Image).MediaVersions)
            .ThenInclude(mv => mv.Streams)
            .Include(mi => (mi as Image).ImageMetadata)
            .Include(mi => (mi as RemoteStream).MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(mi => (mi as RemoteStream).MediaVersions)
            .ThenInclude(mv => mv.Streams)
            .Include(mi => (mi as RemoteStream).RemoteStreamMetadata)
            .AsSplitQuery()
            .SingleOrDefaultAsync(mi => mi.Id == mediaItemId, cancellationToken)
            .Map(Optional);
    }

    public async Task<Option<int>> GetPlexMediaSourceIdForLibraryPath(int libraryPathId)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync();
        return await dbContext.Connection.QuerySingleOrDefaultAsync<int>(
                @"SELECT PMS.Id FROM PlexMediaSource PMS
                  INNER JOIN Library L on PMS.Id = L.MediaSourceId
                  INNER JOIN LibraryPath LP on L.Id = LP.LibraryId
                  WHERE LP.Id = @LibraryPathId",
                new { LibraryPathId = libraryPathId })
            .Map(Optional);
    }

    public async Task<string> GetCollectionName(int collectionId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Collections
            .AsNoTracking()
            .Where(c => c.Id == collectionId)
            .Map(c => c.Name)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<string> GetSmartCollectionName(int smartCollectionId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.SmartCollections
            .AsNoTracking()
            .Where(c => c.Id == smartCollectionId)
            .Map(c => c.Name)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<Option<MediaItem>> GetMediaItemForPlayoutHistory(
        int mediaItemId,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.MediaItems
            .AsNoTracking()
            .Include(i => i.LibraryPath)
            .ThenInclude(lp => lp.Library)
            .ThenInclude(l => l.MediaSource)
            .Include(i => (i as Movie).MovieMetadata)
            .Include(i => (i as Episode).EpisodeMetadata)
            .Include(i => (i as Episode).Season)
            .ThenInclude(s => s.Show)
            .ThenInclude(s => s.ShowMetadata)
            .Include(i => (i as OtherVideo).OtherVideoMetadata)
            .Include(i => (i as Image).ImageMetadata)
            .Include(i => (i as RemoteStream).RemoteStreamMetadata)
            .Include(i => (i as Song).SongMetadata)
            .Include(i => (i as MusicVideo).MusicVideoMetadata)
            .Include(i => (i as MusicVideo).Artist)
            .ThenInclude(a => a.ArtistMetadata)
            .SelectOneAsync(i => i.Id, i => i.Id == mediaItemId, cancellationToken);
    }

    public async Task<List<Channel>> GetAllChannels(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Channels
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }

    public async Task<List<FFmpegProfile>> GetAllFFmpegProfilesWithResolution(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.FFmpegProfiles
            .AsNoTracking()
            .Include(p => p.Resolution)
            .ToListAsync(cancellationToken);
    }

    public async Task<Option<MediaItem>> GetMediaItemWithSubtitles(
        int mediaItemId,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.MediaItems
            .AsNoTracking()
            .Include(mi => (mi as Movie).MovieMetadata)
            .ThenInclude(mm => mm.Subtitles)
            .Include(mi => (mi as Episode).EpisodeMetadata)
            .ThenInclude(mm => mm.Subtitles)
            .Include(mi => (mi as OtherVideo).OtherVideoMetadata)
            .ThenInclude(mm => mm.Subtitles)
            .SelectOneAsync(mi => mi.Id, mi => mi.Id == mediaItemId, cancellationToken);
    }

    public async Task<Option<Channel>> GetChannelById(int channelId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Channels
            .AsNoTracking()
            .SelectOneAsync(c => c.Id, c => c.Id == channelId, cancellationToken);
    }

    public async Task<Channel> GetChannelWithArtwork(int channelId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Channels
            .AsNoTracking()
            .Include(c => c.Artwork)
            .SingleAsync(c => c.Id == channelId, cancellationToken);
    }

    public async Task<List<PlayoutItem>> GetPlayoutItemsInWindow(
        int channelId,
        DateTime windowStart,
        DateTime windowFinish,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.PlayoutItems
            .AsNoTracking()
            .Where(i => i.Playout.ChannelId == channelId && i.Finish > windowStart && i.Start < windowFinish)
            .IncludeForNextPlayout()
            .AsSplitQuery()
            .OrderBy(i => i.Start)
            .ToListAsync(cancellationToken);
    }

    public async Task<Option<FFmpegProfile>> GetFFmpegProfileWithResolution(
        int ffmpegProfileId,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.FFmpegProfiles
            .Include(p => p.Resolution)
            .SelectOneAsync(p => p.Id, p => p.Id == ffmpegProfileId, cancellationToken);
    }
}
