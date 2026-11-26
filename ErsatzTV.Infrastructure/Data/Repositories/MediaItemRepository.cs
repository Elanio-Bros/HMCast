using System.Collections.Immutable;
using System.Globalization;
using Dapper;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Extensions;
using ErsatzTV.Core.Interfaces.Metadata;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Metadata;
using ErsatzTV.Infrastructure.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ErsatzTV.Infrastructure.Data.Repositories;

public class MediaItemRepository(
    IDbContextFactory<TvContext> dbContextFactory,
    ILanguageCodeService languageCodeService) : IMediaItemRepository
{
    public async Task<List<CultureInfo>> GetAllKnownCultures()
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync();

        var result = new System.Collections.Generic.HashSet<CultureInfo>();

        CultureInfo[] allCultures = CultureInfo.GetCultures(CultureTypes.NeutralCultures);
        foreach (LanguageCode code in await dbContext.LanguageCodes.ToListAsync())
        {
            Option<CultureInfo> maybeCulture = allCultures.Find(c =>
                string.Equals(code.ThreeCode1, c.ThreeLetterISOLanguageName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(
                    code.ThreeCode2,
                    c.ThreeLetterISOLanguageName,
                    StringComparison.OrdinalIgnoreCase));
            foreach (CultureInfo culture in maybeCulture)
            {
                result.Add(culture);
            }
        }

        return result.ToList();
    }

    public async Task<List<LanguageCodeAndName>> GetAllLanguageCodesAndNames()
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync();

        var result = new System.Collections.Generic.HashSet<LanguageCodeAndName>();

        CultureInfo[] allCultures = CultureInfo.GetCultures(CultureTypes.NeutralCultures);
        List<string> mediaCodes = await GetAllLanguageCodes();
        var unseenCodes = new System.Collections.Generic.HashSet<string>(mediaCodes);
        foreach (string mediaCode in mediaCodes)
        {
            foreach (string code in languageCodeService.GetAllLanguageCodes(mediaCode))
            {
                Option<CultureInfo> maybeCulture = allCultures.Find(c => string.Equals(
                    code,
                    c.ThreeLetterISOLanguageName,
                    StringComparison.OrdinalIgnoreCase));

                foreach (CultureInfo culture in maybeCulture)
                {
                    unseenCodes.Remove(mediaCode);
                    unseenCodes.Remove(code);
                    result.Add(new LanguageCodeAndName(culture.ThreeLetterISOLanguageName, culture.EnglishName));
                }
            }
        }

        // every language code from the db must appear in the results
        // entries that have no culture info (and thus english name) will just use the code twice
        foreach (string mediaCode in unseenCodes.Where(c => !string.IsNullOrWhiteSpace(c)))
        {
            result.Add(new LanguageCodeAndName(mediaCode, mediaCode));
        }

        return result.ToList();
    }

    public async Task<List<int>> FlagFileNotFound(LibraryPath libraryPath, string path)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync();

        List<int> ids = await dbContext.Connection.QueryAsync<int>(
                @"SELECT M.Id
                FROM MediaItem M
                INNER JOIN MediaVersion MV on M.Id = COALESCE(MovieId, MusicVideoId, OtherVideoId, SongId, ImageId, RemoteStreamId, EpisodeId)
                INNER JOIN MediaFile MF on MV.Id = MF.MediaVersionId
                WHERE M.LibraryPathId = @LibraryPathId AND MF.Path = @Path",
                new { LibraryPathId = libraryPath.Id, Path = path })
            .Map(result => result.ToList());

        await dbContext.Connection.ExecuteAsync(
            @"UPDATE MediaItem SET State = 1 WHERE Id IN @Ids",
            new { Ids = ids });

        return ids;
    }

    public async Task<ImmutableHashSet<string>> GetAllTrashedItems(LibraryPath libraryPath)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync();
        return await dbContext.Connection.QueryAsync<string>(
                @"SELECT MF.Path
                FROM MediaItem M
                INNER JOIN MediaVersion MV on M.Id = COALESCE(MovieId, MusicVideoId, OtherVideoId, SongId, EpisodeId, ImageId, RemoteStreamId)
                INNER JOIN MediaFile MF on MV.Id = MF.MediaVersionId
                WHERE M.State IN (1,2) AND M.LibraryPathId = @LibraryPathId",
                new { LibraryPathId = libraryPath.Id })
            .Map(list => list.ToImmutableHashSet());
    }

    public async Task SetInterlacedRatio(MediaItem mediaItem, double interlacedRatio)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync();

        var mediaVersion = mediaItem.GetHeadVersion();
        mediaVersion.InterlacedRatio = interlacedRatio;

        await dbContext.Connection.ExecuteAsync(
            @"UPDATE MediaVersion SET InterlacedRatio = @InterlacedRatio WHERE Id = @Id",
            new { mediaVersion.Id, InterlacedRatio = interlacedRatio });
    }

    public async Task<Unit> FlagNormal(MediaItem mediaItem)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync();

        mediaItem.State = MediaItemState.Normal;

        return await dbContext.Connection.ExecuteAsync(
            @"UPDATE MediaItem SET State = 0 WHERE Id = @Id",
            new { mediaItem.Id }).ToUnit();
    }

    public async Task<Either<BaseError, Unit>> DeleteItems(List<int> mediaItemIds)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync();

        foreach (int mediaItemId in mediaItemIds)
        {
            await dbContext.Connection.ExecuteAsync(
                "DELETE FROM MediaItem WHERE Id = @Id",
                new { Id = mediaItemId });
        }

        return Unit.Default;
    }

    public static async Task<bool> MediaFileAlreadyExists(
        MediaItem incoming,
        int libraryPathId,
        TvContext dbContext,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        string path = incoming.GetHeadVersion().MediaFiles.Head().Path;
        return await MediaFileAlreadyExists(path, libraryPathId, dbContext, logger, cancellationToken);
    }

    public static async Task<bool> MediaFileAlreadyExists(
        string path,
        int libraryPathId,
        TvContext dbContext,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        Option<int> maybeMediaItemId = await dbContext.Connection
            .QuerySingleOrDefaultAsync<int?>(
                @"select coalesce(EpisodeId, MovieId, MusicVideoId, OtherVideoId, SongId, ImageId, RemoteStreamId) as MediaItemId
                     from MediaVersion MV
                     inner join MediaFile MF on MV.Id = MF.MediaVersionId
                     where MF.PathHash = @PathHash",
                new { PathHash = PathUtils.GetPathHash(path) })
            .Map(Optional);

        foreach (int mediaItemId in maybeMediaItemId)
        {
            Option<MediaItem> maybeMediaItem = await dbContext.MediaItems
                .AsNoTracking()
                .Include(mi => mi.LibraryPath)
                .ThenInclude(lp => lp.Library)
                .SelectOneAsync(mi => mi.Id, mi => mi.Id == mediaItemId, cancellationToken);

            foreach (MediaItem mediaItem in maybeMediaItem)
            {
                Option<Library> maybeIncomingLibrary = await dbContext.Libraries
                    .AsNoTracking()
                    .Filter(l => l.Paths.Any(p => p.Id == libraryPathId))
                    .SingleOrDefaultAsync(cancellationToken)
                    .Map(Optional);

                foreach (Library incomingLibrary in maybeIncomingLibrary)
                {
                    string incomingLibraryType = incomingLibrary switch
                    {
                        PlexLibrary => "Plex Library",
                        EmbyLibrary => "Emby Library",
                        JellyfinLibrary => "Jellyfin Library",
                        _ => "Local Library"
                    };

                    string existingLibraryType = mediaItem.LibraryPath.Library switch
                    {
                        PlexLibrary => "Plex Library",
                        EmbyLibrary => "Emby Library",
                        JellyfinLibrary => "Jellyfin Library",
                        _ => "Local Library"
                    };

                    string libraryName = mediaItem.LibraryPath.Library.Name;
                    logger.LogWarning(
                        "Unable to add media item to {IncomingLibraryType} '{IncomingLibraryName}'; {LibraryType} '{LibraryName}' already contains path {Path}",
                        incomingLibraryType,
                        incomingLibrary.Name,
                        existingLibraryType,
                        libraryName,
                        path);

                    return true;
                }
            }
        }

        return false;
    }

    private async Task<List<string>> GetAllLanguageCodes()
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync();
        return await dbContext.Connection.QueryAsync<string>(
                @"SELECT LanguageCode FROM
                    (SELECT Language AS LanguageCode
                    FROM MediaStream WHERE Language IS NOT NULL
                    UNION ALL SELECT Language AS LanguageCode
                    FROM Subtitle WHERE Language IS NOT NULL
                    UNION ALL SELECT PreferredAudioLanguageCode AS LanguageCode
                    FROM Channel WHERE PreferredAudioLanguageCode IS NOT NULL) AS A
                    GROUP BY LanguageCode
                    ORDER BY COUNT(LanguageCode) DESC")
            .Map(result => result.ToList());
    }

    public async Task DeleteOrphanedSubtitles(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        IEnumerable<int> toDelete = await dbContext.Connection.QueryAsync<int>(
            """
            SELECT S.Id FROM Subtitle S
                WHERE S.ArtistMetadataId IS NULL AND S.EpisodeMetadataId IS NULL
                AND S.ImageMetadataId IS NULL AND S.MovieMetadataId IS NULL
                AND S.MusicVideoMetadataId IS NULL AND S.OtherVideoMetadataId IS NULL
                AND S.RemoteStreamMetadataId IS NULL AND S.SeasonMetadataId IS NULL
                AND S.ShowMetadataId IS NULL AND S.SongMetadataId IS NULL
            """);

        // only local sidecars need a path; media server sidecars are fetched by stream index
        IEnumerable<int> toDeleteExternal = await dbContext.Connection.QueryAsync<int>(
            """
            SELECT S.Id FROM Subtitle S
                WHERE S.SubtitleKind = 1 AND (S.Path IS NULL OR S.Path = '')
                AND S.Id IN (
                    SELECT S2.Id FROM Subtitle S2
                        INNER JOIN MovieMetadata MM ON MM.Id = S2.MovieMetadataId
                        INNER JOIN MediaItem MI ON MI.Id = MM.MovieId
                        INNER JOIN LibraryPath LP ON LP.Id = MI.LibraryPathId
                        INNER JOIN LocalLibrary LL ON LL.Id = LP.LibraryId
                    UNION
                    SELECT S2.Id FROM Subtitle S2
                        INNER JOIN EpisodeMetadata EM ON EM.Id = S2.EpisodeMetadataId
                        INNER JOIN MediaItem MI ON MI.Id = EM.EpisodeId
                        INNER JOIN LibraryPath LP ON LP.Id = MI.LibraryPathId
                        INNER JOIN LocalLibrary LL ON LL.Id = LP.LibraryId
                    UNION
                    SELECT S2.Id FROM Subtitle S2
                        INNER JOIN MusicVideoMetadata MVM ON MVM.Id = S2.MusicVideoMetadataId
                        INNER JOIN MediaItem MI ON MI.Id = MVM.MusicVideoId
                        INNER JOIN LibraryPath LP ON LP.Id = MI.LibraryPathId
                        INNER JOIN LocalLibrary LL ON LL.Id = LP.LibraryId
                    UNION
                    SELECT S2.Id FROM Subtitle S2
                        INNER JOIN OtherVideoMetadata OVM ON OVM.Id = S2.OtherVideoMetadataId
                        INNER JOIN MediaItem MI ON MI.Id = OVM.OtherVideoId
                        INNER JOIN LibraryPath LP ON LP.Id = MI.LibraryPathId
                        INNER JOIN LocalLibrary LL ON LL.Id = LP.LibraryId
                )
            """);

        foreach (int id in toDelete.Concat(toDeleteExternal).Distinct())
        {
            await dbContext.Connection.ExecuteAsync(
                new CommandDefinition(
                    "DELETE FROM Subtitle WHERE Id = @Id",
                    new { Id = id },
                    cancellationToken: cancellationToken));
        }
    }

    public async Task<Either<BaseError, Unit>> AddMediaSkip(
        int mediaItemId,
        TimeSpan start,
        TimeSpan endTime,
        MediaSkipKind kind,
        MediaSkipSource source,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        MediaItem mediaItem = await dbContext.MediaItems
            .Include(mi => mi.MediaSkips)
            .FirstOrDefaultAsync(mi => mi.Id == mediaItemId, cancellationToken);

        if (mediaItem == null)
        {
            return BaseError.New($"MediaItem {mediaItemId} does not exist.");
        }

        var skip = new MediaSkip
        {
            MediaItemId = mediaItemId,
            Start = start,
            End = endTime,
            Kind = kind,
            Source = source
        };

        dbContext.MediaSkips.Add(skip);
        mediaItem.MediaSkips.Add(skip);

        await dbContext.SaveChangesAsync(cancellationToken);
        return Unit.Default;
    }

    public async Task<Option<MediaItem>> GetWithMediaFilesForSkipAnalysis(
        int mediaItemId,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.MediaItems
            .Include(mi => (mi as Movie).MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(mi => (mi as Episode).MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .FirstOrDefaultAsync(mi => mi.Id == mediaItemId, cancellationToken)
            .Map(Optional);
    }

    public async Task BulkUpdateMediaSkips(
        List<int> mediaItemIds,
        TimeSpan? introDuration,
        TimeSpan? finishDuration,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        List<MediaItem> mediaItems = await dbContext.MediaItems
            .Include(mi => mi.MediaSkips)
            .Include(mi => (mi as Episode).MediaVersions)
            .Include(mi => (mi as Movie).MediaVersions)
            .Where(mi => mediaItemIds.Contains(mi.Id))
            .ToListAsync(cancellationToken);

        foreach (MediaItem mediaItem in mediaItems)
        {
            TimeSpan duration = mediaItem.GetHeadVersion()?.Duration ?? TimeSpan.Zero;
            if (duration == TimeSpan.Zero)
            {
                continue;
            }

            if (introDuration.HasValue)
            {
                MediaSkip introSkip = mediaItem.MediaSkips.Find(ms => ms.Kind == MediaSkipKind.Intro);
                if (introSkip != null)
                {
                    if (introSkip.Source != MediaSkipSource.Manual)
                    {
                        introSkip.Start = TimeSpan.Zero;
                        introSkip.End = introDuration.Value;
                        introSkip.Source = MediaSkipSource.Bulk;
                    }
                }
                else
                {
                    introSkip = new MediaSkip
                    {
                        MediaItemId = mediaItem.Id,
                        Kind = MediaSkipKind.Intro,
                        Start = TimeSpan.Zero,
                        End = introDuration.Value,
                        Source = MediaSkipSource.Bulk
                    };
                    dbContext.MediaSkips.Add(introSkip);
                    mediaItem.MediaSkips.Add(introSkip);
                }
            }

            if (finishDuration.HasValue)
            {
                MediaSkip outroSkip = mediaItem.MediaSkips.Find(ms => ms.Kind == MediaSkipKind.Finish);
                TimeSpan startOutro = duration - finishDuration.Value;
                if (startOutro < TimeSpan.Zero)
                {
                    startOutro = TimeSpan.Zero;
                }

                if (outroSkip != null)
                {
                    if (outroSkip.Source != MediaSkipSource.Manual)
                    {
                        outroSkip.Start = startOutro;
                        outroSkip.End = duration;
                        outroSkip.Source = MediaSkipSource.Bulk;
                    }
                }
                else
                {
                    outroSkip = new MediaSkip
                    {
                        MediaItemId = mediaItem.Id,
                        Kind = MediaSkipKind.Finish,
                        Start = startOutro,
                        End = duration,
                        Source = MediaSkipSource.Bulk
                    };
                    dbContext.MediaSkips.Add(outroSkip);
                    mediaItem.MediaSkips.Add(outroSkip);
                }
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<Either<BaseError, Unit>> CopyMediaSkipsToItems(
        int sourceMediaItemId,
        List<int> selectedSkipIds,
        List<int> targetMediaItemIds,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        List<MediaSkip> sourceSkips = await dbContext.MediaSkips
            .Where(ms => ms.MediaItemId == sourceMediaItemId && selectedSkipIds.Contains(ms.Id))
            .ToListAsync(cancellationToken);

        if (sourceSkips.Count == 0)
        {
            return BaseError.New("No cutouts found to replicate.");
        }

        MediaItem sourceItem = await dbContext.MediaItems
            .Include(mi => (mi as Movie).MediaVersions)
            .Include(mi => (mi as Episode).MediaVersions)
            .Include(mi => (mi as OtherVideo).MediaVersions)
            .Include(mi => (mi as MusicVideo).MediaVersions)
            .Include(mi => (mi as Song).MediaVersions)
            .FirstOrDefaultAsync(mi => mi.Id == sourceMediaItemId, cancellationToken);

        TimeSpan sourceDuration = sourceItem?.GetHeadVersion()?.Duration ?? TimeSpan.Zero;

        List<MediaItem> targetItems = await dbContext.MediaItems
            .Include(mi => mi.MediaSkips)
            .Include(mi => (mi as Movie).MediaVersions)
            .Include(mi => (mi as Episode).MediaVersions)
            .Include(mi => (mi as OtherVideo).MediaVersions)
            .Include(mi => (mi as MusicVideo).MediaVersions)
            .Include(mi => (mi as Song).MediaVersions)
            .Where(mi => targetMediaItemIds.Contains(mi.Id) && mi.Id != sourceMediaItemId)
            .ToListAsync(cancellationToken);

        foreach (MediaItem targetItem in targetItems)
        {
            TimeSpan targetDuration = targetItem.GetHeadVersion()?.Duration ?? TimeSpan.Zero;

            foreach (MediaSkip src in sourceSkips)
            {
                TimeSpan skipDuration = src.End - src.Start;
                if (skipDuration <= TimeSpan.Zero)
                {
                    continue;
                }

                TimeSpan targetStart = src.Start;
                TimeSpan targetEnd = src.End;

                switch (src.Kind)
                {
                    case MediaSkipKind.Intro:
                    case MediaSkipKind.Recap:
                        targetStart = src.Start;
                        targetEnd = targetStart + skipDuration;

                        if (targetDuration > TimeSpan.Zero && targetStart >= targetDuration)
                        {
                            continue;
                        }

                        if (targetDuration > TimeSpan.Zero && targetEnd > targetDuration)
                        {
                            targetEnd = targetDuration;
                        }
                        break;

                    case MediaSkipKind.Finish:
                    case MediaSkipKind.Preview:
                        if (targetDuration > TimeSpan.Zero)
                        {
                            TimeSpan offsetFromSourceEnd = sourceDuration > TimeSpan.Zero && sourceDuration >= src.End
                                ? sourceDuration - src.End
                                : TimeSpan.Zero;

                            targetEnd = targetDuration - offsetFromSourceEnd;
                            targetStart = targetEnd - skipDuration;

                            if (targetStart < TimeSpan.Zero) targetStart = TimeSpan.Zero;
                            if (targetEnd > targetDuration) targetEnd = targetDuration;
                        }
                        break;

                    case MediaSkipKind.Cut:
                    default:
                        targetStart = src.Start;
                        targetEnd = src.End;

                        if (targetDuration > TimeSpan.Zero && targetStart >= targetDuration)
                        {
                            continue;
                        }

                        if (targetDuration > TimeSpan.Zero && targetEnd > targetDuration)
                        {
                            targetEnd = targetDuration;
                        }
                        break;
                }

                if (targetEnd <= targetStart)
                {
                    continue;
                }

                bool alreadyExists = targetItem.MediaSkips.Any(ms =>
                    ms.Kind == src.Kind &&
                    ms.Start == targetStart &&
                    ms.End == targetEnd);

                if (!alreadyExists)
                {
                    if (src.Kind == MediaSkipKind.Intro || src.Kind == MediaSkipKind.Finish)
                    {
                        MediaSkip existingSameKind = targetItem.MediaSkips.FirstOrDefault(ms => ms.Kind == src.Kind);
                        if (existingSameKind != null)
                        {
                            existingSameKind.Start = targetStart;
                            existingSameKind.End = targetEnd;
                            existingSameKind.Source = MediaSkipSource.Manual;
                            continue;
                        }
                    }

                    var newSkip = new MediaSkip
                    {
                        MediaItemId = targetItem.Id,
                        Start = targetStart,
                        End = targetEnd,
                        Kind = src.Kind,
                        Source = MediaSkipSource.Manual
                    };
                    dbContext.MediaSkips.Add(newSkip);
                    targetItem.MediaSkips.Add(newSkip);
                }
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return Unit.Default;
    }

    public async Task RemoveMediaSkip(int mediaSkipId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        MediaSkip skip = await dbContext.MediaSkips
            .FirstOrDefaultAsync(ms => ms.Id == mediaSkipId, cancellationToken);

        if (skip != null)
        {
            dbContext.MediaSkips.Remove(skip);
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task RemoveMediaSkips(List<int> mediaSkipIds, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        List<MediaSkip> skips = await dbContext.MediaSkips
            .Where(ms => mediaSkipIds.Contains(ms.Id))
            .ToListAsync(cancellationToken);

        if (skips.Count != 0)
        {
            dbContext.MediaSkips.RemoveRange(skips);
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task<Either<BaseError, Unit>> UpdateMediaSkips(
        int mediaItemId,
        IEnumerable<(TimeSpan Start, TimeSpan End, MediaSkipKind Kind)> skips,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        MediaItem mediaItem = await dbContext.MediaItems
            .Include(mi => mi.MediaSkips)
            .FirstOrDefaultAsync(mi => mi.Id == mediaItemId, cancellationToken);

        if (mediaItem == null)
        {
            return BaseError.New($"MediaItem with ID {mediaItemId} was not found.");
        }

        var existingManualSkips = mediaItem.MediaSkips.Where(s => s.Source == MediaSkipSource.Manual).ToList();
        foreach (MediaSkip skip in existingManualSkips)
        {
            dbContext.MediaSkips.Remove(skip);
            mediaItem.MediaSkips.Remove(skip);
        }

        foreach ((TimeSpan start, TimeSpan end, MediaSkipKind kind) in skips)
        {
            if (end > start)
            {
                var newSkip = new MediaSkip
                {
                    MediaItemId = mediaItemId,
                    Start = start,
                    End = end,
                    Kind = kind,
                    Source = MediaSkipSource.Manual
                };
                dbContext.MediaSkips.Add(newSkip);
                mediaItem.MediaSkips.Add(newSkip);
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return Unit.Default;
    }

    public async Task<Either<BaseError, Unit>> UpdateSingleMediaSkip(
        int mediaSkipId,
        TimeSpan start,
        TimeSpan endTime,
        MediaSkipKind kind,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        MediaSkip skip = await dbContext.MediaSkips
            .FirstOrDefaultAsync(ms => ms.Id == mediaSkipId, cancellationToken);

        if (skip == null)
        {
            return BaseError.New($"MediaSkip with ID {mediaSkipId} was not found.");
        }

        skip.Start = start;
        skip.End = endTime;
        skip.Kind = kind;
        skip.Source = MediaSkipSource.Manual;

        await dbContext.SaveChangesAsync(cancellationToken);
        return Unit.Default;
    }

    public async Task<Either<BaseError, Unit>> UpdateBasicMetadata(
        int mediaItemId,
        string title,
        string sortTitle,
        string originalTitle,
        int? year,
        string contentRating,
        string plot,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        MovieMetadata movieMeta = await dbContext.MovieMetadata.FirstOrDefaultAsync(m => m.MovieId == mediaItemId, cancellationToken);
        if (movieMeta != null)
        {
            movieMeta.Title = title ?? movieMeta.Title;
            movieMeta.SortTitle = sortTitle ?? movieMeta.SortTitle;
            movieMeta.OriginalTitle = originalTitle ?? movieMeta.OriginalTitle;
            movieMeta.Year = year ?? movieMeta.Year;
            movieMeta.ContentRating = contentRating ?? movieMeta.ContentRating;
            movieMeta.Plot = plot ?? movieMeta.Plot;
            movieMeta.DateUpdated = DateTime.UtcNow;
            await dbContext.SaveChangesAsync(cancellationToken);
            return Unit.Default;
        }

        EpisodeMetadata episodeMeta = await dbContext.EpisodeMetadata.FirstOrDefaultAsync(e => e.EpisodeId == mediaItemId, cancellationToken);
        if (episodeMeta != null)
        {
            episodeMeta.Title = title ?? episodeMeta.Title;
            episodeMeta.SortTitle = sortTitle ?? episodeMeta.SortTitle;
            episodeMeta.OriginalTitle = originalTitle ?? episodeMeta.OriginalTitle;
            episodeMeta.Year = year ?? episodeMeta.Year;
            episodeMeta.Plot = plot ?? episodeMeta.Plot;
            episodeMeta.DateUpdated = DateTime.UtcNow;
            await dbContext.SaveChangesAsync(cancellationToken);
            return Unit.Default;
        }

        ShowMetadata showMeta = await dbContext.ShowMetadata.FirstOrDefaultAsync(s => s.ShowId == mediaItemId, cancellationToken);
        if (showMeta != null)
        {
            showMeta.Title = title ?? showMeta.Title;
            showMeta.SortTitle = sortTitle ?? showMeta.SortTitle;
            showMeta.OriginalTitle = originalTitle ?? showMeta.OriginalTitle;
            showMeta.Year = year ?? showMeta.Year;
            showMeta.ContentRating = contentRating ?? showMeta.ContentRating;
            showMeta.Plot = plot ?? showMeta.Plot;
            showMeta.DateUpdated = DateTime.UtcNow;
            await dbContext.SaveChangesAsync(cancellationToken);
            return Unit.Default;
        }

        OtherVideoMetadata otherMeta = await dbContext.OtherVideoMetadata.FirstOrDefaultAsync(ov => ov.OtherVideoId == mediaItemId, cancellationToken);
        if (otherMeta != null)
        {
            otherMeta.Title = title ?? otherMeta.Title;
            otherMeta.SortTitle = sortTitle ?? otherMeta.SortTitle;
            otherMeta.OriginalTitle = originalTitle ?? otherMeta.OriginalTitle;
            otherMeta.Year = year ?? otherMeta.Year;
            otherMeta.ContentRating = contentRating ?? otherMeta.ContentRating;
            otherMeta.Plot = plot ?? otherMeta.Plot;
            otherMeta.DateUpdated = DateTime.UtcNow;
            await dbContext.SaveChangesAsync(cancellationToken);
            return Unit.Default;
        }

        MusicVideoMetadata musicVideoMeta = await dbContext.MusicVideoMetadata.FirstOrDefaultAsync(mv => mv.MusicVideoId == mediaItemId, cancellationToken);
        if (musicVideoMeta != null)
        {
            musicVideoMeta.Title = title ?? musicVideoMeta.Title;
            musicVideoMeta.SortTitle = sortTitle ?? musicVideoMeta.SortTitle;
            musicVideoMeta.OriginalTitle = originalTitle ?? musicVideoMeta.OriginalTitle;
            musicVideoMeta.Year = year ?? musicVideoMeta.Year;
            musicVideoMeta.Plot = plot ?? musicVideoMeta.Plot;
            musicVideoMeta.DateUpdated = DateTime.UtcNow;
            await dbContext.SaveChangesAsync(cancellationToken);
            return Unit.Default;
        }

        SongMetadata songMeta = await dbContext.SongMetadata.FirstOrDefaultAsync(s => s.SongId == mediaItemId, cancellationToken);
        if (songMeta != null)
        {
            songMeta.Title = title ?? songMeta.Title;
            songMeta.SortTitle = sortTitle ?? songMeta.SortTitle;
            songMeta.OriginalTitle = originalTitle ?? songMeta.OriginalTitle;
            songMeta.Year = year ?? songMeta.Year;
            songMeta.DateUpdated = DateTime.UtcNow;
            await dbContext.SaveChangesAsync(cancellationToken);
            return Unit.Default;
        }

        return BaseError.New($"Nenhum metadado encontrado para MediaItemId {mediaItemId}");
    }

    public async Task UpdateFlags(
        List<int> mediaItemIds,
        bool showIntro,
        bool showFinish,
        bool showPreview,
        bool showRecap,
        bool showCut,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        List<MediaItem> mediaItems = await dbContext.MediaItems
            .Where(mi => mediaItemIds.Contains(mi.Id))
            .ToListAsync(cancellationToken);

        foreach (MediaItem mediaItem in mediaItems)
        {
            mediaItem.ShowIntro = showIntro;
            mediaItem.ShowFinish = showFinish;
            mediaItem.ShowPreview = showPreview;
            mediaItem.ShowRecap = showRecap;
            mediaItem.ShowCut = showCut;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<Option<MediaItem>> GetForFilterDetails(int mediaItemId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.MediaItems
            .AsNoTracking()
            .Include(m => m.LibraryPath)
            .Include(m => m.Collections)
            .FirstOrDefaultAsync(m => m.Id == mediaItemId, cancellationToken)
            .Map(Optional);
    }

    public async Task<Option<MediaItem>> GetForInfo(int mediaItemId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.MediaItems
            .AsNoTracking()
            .AsSplitQuery()
            .Include(i => i.LibraryPath)
            .ThenInclude(lp => lp.Library)
            .ThenInclude(l => l.MediaSource)
            .Include(i => (i as Movie).MovieMetadata)
            .ThenInclude(mm => mm.Subtitles)
            .Include(i => (i as Movie).MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(i => (i as Movie).MediaVersions)
            .ThenInclude(mv => mv.Chapters)
            .Include(i => (i as Movie).MediaVersions)
            .ThenInclude(mv => mv.Streams)
            .Include(i => (i as Episode).MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(i => (i as Episode).MediaVersions)
            .ThenInclude(mv => mv.Chapters)
            .Include(i => (i as Episode).MediaVersions)
            .ThenInclude(mv => mv.Streams)
            .Include(i => (i as Episode).EpisodeMetadata)
            .ThenInclude(em => em.Subtitles)
            .Include(i => (i as Episode).Season)
            .ThenInclude(s => s.Show)
            .ThenInclude(s => s.ShowMetadata)
            .Include(i => (i as OtherVideo).OtherVideoMetadata)
            .ThenInclude(ovm => ovm.Subtitles)
            .Include(i => (i as OtherVideo).MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(i => (i as OtherVideo).MediaVersions)
            .ThenInclude(mv => mv.Chapters)
            .Include(i => (i as OtherVideo).MediaVersions)
            .ThenInclude(mv => mv.Streams)
            .Include(i => (i as Image).ImageMetadata)
            .ThenInclude(im => im.Subtitles)
            .Include(i => (i as Image).MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(i => (i as Image).MediaVersions)
            .ThenInclude(mv => mv.Chapters)
            .Include(i => (i as Image).MediaVersions)
            .ThenInclude(mv => mv.Streams)
            .Include(i => (i as RemoteStream).RemoteStreamMetadata)
            .ThenInclude(rsm => rsm.Subtitles)
            .Include(i => (i as RemoteStream).MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(i => (i as RemoteStream).MediaVersions)
            .ThenInclude(mv => mv.Chapters)
            .Include(i => (i as RemoteStream).MediaVersions)
            .ThenInclude(mv => mv.Streams)
            .Include(i => (i as Song).SongMetadata)
            .ThenInclude(sm => sm.Subtitles)
            .Include(i => (i as Song).MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(i => (i as Song).MediaVersions)
            .ThenInclude(mv => mv.Chapters)
            .Include(i => (i as Song).MediaVersions)
            .ThenInclude(mv => mv.Streams)
            .Include(i => (i as MusicVideo).MusicVideoMetadata)
            .ThenInclude(mvm => mvm.Subtitles)
            .Include(i => (i as MusicVideo).MediaVersions)
            .ThenInclude(mv => mv.MediaFiles)
            .Include(i => (i as MusicVideo).MediaVersions)
            .ThenInclude(mv => mv.Chapters)
            .Include(i => (i as MusicVideo).MediaVersions)
            .ThenInclude(mv => mv.Streams)
            .Include(i => (i as MusicVideo).Artist)
            .ThenInclude(a => a.ArtistMetadata)
            .SelectOneAsync(i => i.Id, i => i.Id == mediaItemId, cancellationToken);
    }

    public async Task<List<MediaSkip>> GetMediaSkips(int mediaItemId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.MediaSkips
            .Where(ms => ms.MediaItemId == mediaItemId)
            .ToListAsync(cancellationToken);
    }
}
