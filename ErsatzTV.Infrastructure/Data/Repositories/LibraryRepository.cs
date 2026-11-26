using System.IO.Abstractions;
using Dapper;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Infrastructure.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ErsatzTV.Infrastructure.Data.Repositories;

public class LibraryRepository(IFileSystem fileSystem, IDbContextFactory<TvContext> dbContextFactory)
    : ILibraryRepository
{
    public async Task<LibraryPath> Add(LibraryPath libraryPath)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync();
        await dbContext.LibraryPaths.AddAsync(libraryPath);
        await dbContext.SaveChangesAsync();
        return libraryPath;
    }

    public async Task<Option<Library>> GetLibrary(int libraryId)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync();
        return await dbContext.Libraries
            .Include(l => l.Paths)
            .ThenInclude(p => p.LibraryFolders)
            .ThenInclude(lf => lf.ImageFolderDuration)
            .OrderBy(l => l.Id)
            .SingleOrDefaultAsync(l => l.Id == libraryId)
            .Map(Optional);
    }

    public async Task<Option<LocalLibrary>> GetLocal(int libraryId)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync();
        return await dbContext.LocalLibraries
            .OrderBy(l => l.Id)
            .SingleOrDefaultAsync(l => l.Id == libraryId)
            .Map(Optional);
    }

    public async Task<List<Library>> GetAll()
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync();
        return await dbContext.Libraries
            .AsNoTracking()
            .Include(l => l.MediaSource)
            .Include(l => l.Paths)
            .ToListAsync();
    }

    public async Task<Unit> UpdateLastScan(Library library)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync();
        return await dbContext.Connection.ExecuteAsync(
            "UPDATE Library SET LastScan = @LastScan WHERE Id = @Id",
            new { library.LastScan, library.Id }).ToUnit();
    }

    public async Task<Unit> UpdateLastScan(LibraryPath libraryPath)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync();
        return await dbContext.Connection.ExecuteAsync(
            "UPDATE LibraryPath SET LastScan = @LastScan WHERE Id = @Id",
            new { libraryPath.LastScan, libraryPath.Id }).ToUnit();
    }

    public async Task<List<LibraryPath>> GetLocalPaths(int libraryId)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync();
        return await dbContext.LocalLibraries
            .Include(l => l.Paths)
            .OrderBy(l => l.Id)
            .SingleOrDefaultAsync(l => l.Id == libraryId)
            .Map(Optional)
            .Match(l => l.Paths, () => new List<LibraryPath>());
    }

    public async Task<int> CountMediaItemsByPath(int libraryPathId)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync();
        return await dbContext.Connection.QuerySingleAsync<int>(
            @"SELECT COUNT(*) FROM MediaItem WHERE LibraryPathId = @LibraryPathId",
            new { LibraryPathId = libraryPathId });
    }

    public async Task SetEtag(
        LibraryPath libraryPath,
        Option<LibraryFolder> knownFolder,
        string path,
        string etag)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync();

        foreach (LibraryFolder folder in knownFolder)
        {
            await dbContext.Connection.ExecuteAsync(
                "UPDATE LibraryFolder SET Etag = @Etag WHERE Id = @Id",
                new { folder.Id, Etag = etag });
        }

        if (knownFolder.IsNone)
        {
            await dbContext.LibraryFolders.AddAsync(
                new LibraryFolder
                {
                    Path = path,
                    Etag = etag,
                    LibraryPathId = libraryPath.Id
                });

            await dbContext.SaveChangesAsync();
        }
    }

    public async Task CleanEtagsForLibraryPath(LibraryPath libraryPath)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync();

        IOrderedEnumerable<LibraryFolder> orderedFolders = libraryPath.LibraryFolders
            .Where(f => !fileSystem.Directory.Exists(f.Path))
            .OrderByDescending(lp => lp.Path.Length);

        foreach (LibraryFolder folder in orderedFolders)
        {
            await dbContext.Connection.ExecuteAsync(
                """
                DELETE FROM LibraryFolder WHERE Id = @LibraryFolderId
                AND NOT EXISTS (SELECT Id FROM MediaFile WHERE LibraryFolderId = @LibraryFolderId)
                AND NOT EXISTS (SELECT Id FROM LibraryFolder WHERE ParentId = @LibraryFolderId)
                """,
                new { LibraryFolderId = folder.Id });
        }
    }

    public async Task<Option<int>> GetParentFolderId(
        LibraryPath libraryPath,
        string folder,
        CancellationToken cancellationToken)
    {
        DirectoryInfo parent = new DirectoryInfo(folder).Parent;
        if (parent is null)
        {
            return Option<int>.None;
        }

        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        return await dbContext.LibraryFolders
            .AsNoTracking()
            .Filter(lf => lf.LibraryPathId == libraryPath.Id)
            .SelectOneAsync(lf => lf.Path, lf => lf.Path == parent.FullName, cancellationToken)
            .MapT(lf => lf.Id);
    }

    public async Task<LibraryFolder> GetOrAddFolder(
        LibraryPath libraryPath,
        Option<int> maybeParentFolder,
        string folder)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync();

        // load from db or create new folder
        LibraryFolder knownFolder = await libraryPath.LibraryFolders
            .Filter(f => f.Path == folder && f.LibraryPathId == libraryPath.Id)
            .HeadOrNone()
            .IfNoneAsync(CreateNewFolder(libraryPath, maybeParentFolder, folder));

        // update parent folder if not present
        foreach (int parentFolder in maybeParentFolder)
        {
            if (knownFolder.ParentId != parentFolder)
            {
                knownFolder.ParentId = parentFolder;

                await dbContext.Connection.ExecuteAsync(
                    "UPDATE LibraryFolder SET ParentId = @ParentId WHERE Id = @Id",
                    new { ParentId = parentFolder, knownFolder.Id });
            }
        }

        // add new folder to library path
        if (knownFolder.Id < 1)
        {
            await dbContext.LibraryFolders.AddAsync(knownFolder);
            await dbContext.SaveChangesAsync();
        }

        return knownFolder;
    }

    public async Task UpdateLibraryFolderId(MediaFile mediaFile, int libraryFolderId)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync();
        mediaFile.LibraryFolderId = libraryFolderId;
        await dbContext.Connection.ExecuteAsync(
            "UPDATE MediaFile SET LibraryFolderId = @LibraryFolderId WHERE Id = @Id",
            new { LibraryFolderId = libraryFolderId, mediaFile.Id });
    }

    public async Task UpdatePath(LibraryPath libraryPath, string normalizedLibraryPath)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync();
        libraryPath.Path = normalizedLibraryPath;
        await dbContext.Connection.ExecuteAsync(
            "UPDATE LibraryPath SET Path = @Path WHERE Id = @Id",
            new { Path = normalizedLibraryPath, libraryPath.Id });
    }

    private static LibraryFolder CreateNewFolder(LibraryPath libraryPath, Option<int> maybeParentFolder, string folder)
    {
        int? parentId = null;
        foreach (int parentFolder in maybeParentFolder)
        {
            parentId = parentFolder;
        }

        return new LibraryFolder
        {
            Path = folder,
            Etag = null,
            LibraryPathId = libraryPath.Id,
            ParentId = parentId
        };
    }

    public async Task<List<LocalLibrary>> GetAllLocalWithPaths(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.LocalLibraries
            .AsNoTracking()
            .Include(ll => ll.Paths)
            .ToListAsync(cancellationToken);
    }

    public async Task<Option<LocalMediaSource>> GetDefaultLocalMediaSource(CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.LocalMediaSources
            .AsNoTracking()
            .OrderBy(lms => lms.Id)
            .FirstOrDefaultAsync(cancellationToken)
            .Map(Optional);
    }

    public async Task<LocalLibrary> AddLocalLibrary(LocalLibrary library, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await dbContext.LocalLibraries.AddAsync(library, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return library;
    }

    public async Task<Option<LocalLibrary>> GetLocalLibraryWithPaths(int id, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.LocalLibraries
            .AsNoTracking()
            .Include(ll => ll.Paths)
            .SelectOneAsync(ll => ll.Id, ll => ll.Id == id, cancellationToken);
    }

    public async Task<(int ChangeCount, List<int> RemovedItemIds)> UpdateLocalLibrary(
        int id,
        string name,
        List<LibraryPath> toAdd,
        System.Collections.Generic.HashSet<int> toRemoveIds,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        LocalLibrary existing = await dbContext.LocalLibraries
            .Include(ll => ll.Paths)
            .FirstOrDefaultAsync(ll => ll.Id == id, cancellationToken);

        if (existing is null)
        {
            return (0, []);
        }

        existing.Name = name;

        var changeCount = 0;

        List<int> itemsToRemove = await dbContext.MediaItems
            .AsNoTracking()
            .Filter(mi => toRemoveIds.Contains(mi.LibraryPathId))
            .Map(mi => mi.Id)
            .ToListAsync(cancellationToken);

        if (toRemoveIds.Count > 0)
        {
            changeCount += await dbContext.Connection.ExecuteAsync(
                "DELETE FROM MediaItem WHERE LibraryPathId IN @Ids",
                new { Ids = toRemoveIds });

            IOrderedQueryable<LibraryFolder> orderedFolders = dbContext.LibraryFolders
                .AsNoTracking()
                .Filter(lf => toRemoveIds.Contains(lf.LibraryPathId))
                .OrderByDescending(lp => lp.Path.Length);

            foreach (LibraryFolder folder in orderedFolders)
            {
                changeCount += await dbContext.Connection.ExecuteAsync(
                    "DELETE FROM LibraryFolder WHERE Id = @LibraryFolderId",
                    new { LibraryFolderId = folder.Id });
            }

            changeCount += await dbContext.LibraryPaths
                .Filter(lp => toRemoveIds.Contains(lp.Id))
                .ExecuteDeleteAsync(cancellationToken);
        }

        existing.Paths.AddRange(toAdd);
        changeCount += await dbContext.SaveChangesAsync(cancellationToken);

        return (changeCount, itemsToRemove);
    }

    public async Task<List<int>> GetMediaItemIdsForLibrary(int libraryId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Connection.QueryAsync<int>(
                """
                SELECT MediaItem.Id FROM MediaItem
                    INNER JOIN LibraryPath LP on MediaItem.LibraryPathId = LP.Id
                    WHERE LP.LibraryId = @LibraryId
                """,
                new { LibraryId = libraryId })
            .Map(result => result.ToList());
    }

    public async Task DeleteLocalLibrary(LocalLibrary localLibrary, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        await dbContext.Connection.ExecuteAsync(
            """
            DELETE FROM MediaItem WHERE Id IN
            (
                SELECT Id FROM
                (
                    SELECT MI.Id FROM MediaItem MI
                    INNER JOIN LibraryPath LP ON MI.LibraryPathId = LP.Id
                    WHERE LP.LibraryId = @LibraryId
                ) AS MI
            )
            """,
            new { LibraryId = localLibrary.Id });

        IOrderedQueryable<LibraryFolder> orderedFolders = dbContext.LibraryFolders
            .Filter(lf => lf.LibraryPath.LibraryId == localLibrary.Id)
            .OrderByDescending(lp => lp.Path.Length);

        foreach (LibraryFolder folder in orderedFolders)
        {
            await dbContext.Connection.ExecuteAsync(
                "DELETE FROM LibraryFolder WHERE Id = @LibraryFolderId",
                new { LibraryFolderId = folder.Id });
        }

        dbContext.LocalLibraries.Remove(localLibrary);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<Option<LibraryPath>> GetLibraryPathWithLibrary(
        int libraryPathId,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.LibraryPaths
            .AsNoTracking()
            .Include(lp => lp.Library)
            .SelectOneAsync(c => c.Id, c => c.Id == libraryPathId, cancellationToken);
    }

    public async Task MoveLibraryPath(
        LibraryPath libraryPath,
        int targetLibraryId,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        LibraryPath tracked = await dbContext.LibraryPaths
            .FirstOrDefaultAsync(lp => lp.Id == libraryPath.Id, cancellationToken);

        if (tracked is not null)
        {
            tracked.LibraryId = targetLibraryId;
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task<List<int>> GetMediaItemIdsForLibraryPath(int libraryPathId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Connection.QueryAsync<int>(
                @"SELECT MediaItem.Id FROM MediaItem WHERE LibraryPathId = @LibraryPathId",
                new { LibraryPathId = libraryPathId })
            .Map(result => result.ToList());
    }

    public async Task<string> GetMediaItemPath(MediaItem mediaItem, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return mediaItem switch
        {
            Movie => await dbContext.Connection.QuerySingleAsync<string>(
                @"SELECT Path FROM MediaFile
                      INNER JOIN MediaVersion MV on MediaFile.MediaVersionId = MV.Id
                      WHERE MV.MovieId = @Id",
                new { mediaItem.Id }),
            Episode => await dbContext.Connection.QuerySingleAsync<string>(
                @"SELECT Path FROM MediaFile
                      INNER JOIN MediaVersion MV on MediaFile.MediaVersionId = MV.Id
                      WHERE MV.EpisodeId = @Id",
                new { mediaItem.Id }),
            MusicVideo => await dbContext.Connection.QuerySingleAsync<string>(
                @"SELECT Path FROM MediaFile
                      INNER JOIN MediaVersion MV on MediaFile.MediaVersionId = MV.Id
                      WHERE MV.MusicVideoId = @Id",
                new { mediaItem.Id }),
            _ => null
        };
    }

    public async Task<Option<Library>> GetLibrary(int libraryId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Libraries
            .AsNoTracking()
            .SelectOneAsync(l => l.Id, l => l.Id == libraryId, cancellationToken);
    }

    public async Task<Option<Library>> GetLibraryWithPaths(int libraryId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Libraries
            .AsNoTracking()
            .Include(l => l.Paths)
            .FirstOrDefaultAsync(l => l.Id == libraryId, cancellationToken)
            .Map(Optional);
    }

    public async Task<Option<LibraryFolder>> GetLibraryFolderWithPath(
        int folderId,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.LibraryFolders
            .AsNoTracking()
            .Include(f => f.LibraryPath)
            .FirstOrDefaultAsync(f => f.Id == folderId, cancellationToken)
            .Map(Optional);
    }

    public async Task<List<LibraryFolder>> GetLibraryFoldersByPathIds(
        List<int> libraryPathIds,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.LibraryFolders
            .AsNoTracking()
            .Where(f => libraryPathIds.Contains(f.LibraryPathId))
            .ToListAsync(cancellationToken);
    }

    public async Task<int> CountMediaItemsByLibrary(int libraryId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Connection.QuerySingleAsync<int>(
            @"SELECT COUNT(*) FROM MediaItem
                  INNER JOIN LibraryPath LP on MediaItem.LibraryPathId = LP.Id
                  WHERE LP.LibraryId = @LibraryId",
            new { LibraryId = libraryId });
    }

    public async Task<(List<int> EmbyIds, List<int> JellyfinIds, List<int> PlexIds)> GetExternalCollectionSourceIds(
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        List<int> embyIds = await dbContext.EmbyMediaSources
            .Filter(ems => ems.Libraries.Any(l => ((EmbyLibrary)l).ShouldSyncItems))
            .Map(ems => ems.Id)
            .ToListAsync(cancellationToken);

        List<int> jellyfinIds = await dbContext.JellyfinMediaSources
            .Filter(jms => jms.Libraries.Any(l => ((JellyfinLibrary)l).ShouldSyncItems))
            .Map(jms => jms.Id)
            .ToListAsync(cancellationToken);

        List<int> plexIds = await dbContext.PlexMediaSources
            .Filter(pms => pms.Libraries.Any(l => ((PlexLibrary)l).ShouldSyncItems))
            .Map(pms => pms.Id)
            .ToListAsync(cancellationToken);

        return (embyIds, jellyfinIds, plexIds);
    }

    public async Task<Dictionary<int, List<int>>> GetDirectMediaItemIdsByFolder(
        List<int> folderIds,
        CancellationToken cancellationToken)
    {
        if (folderIds.Count == 0)
        {
            return new Dictionary<int, List<int>>();
        }

        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var folderPairs = await dbContext.Connection.QueryAsync<(int LibraryFolderId, int MediaItemId)>(
            @"SELECT mf.LibraryFolderId, COALESCE(mv.OtherVideoId, mv.MovieId, mv.EpisodeId, mv.MusicVideoId, mv.SongId, mv.ImageId) AS MediaItemId
              FROM MediaFile mf
              INNER JOIN MediaVersion mv ON mf.MediaVersionId = mv.Id
              WHERE mf.LibraryFolderId IN @folderIds",
            new { folderIds });

        return folderPairs
            .Where(p => p.MediaItemId > 0)
            .GroupBy(p => p.LibraryFolderId)
            .ToDictionary(g => g.Key, g => g.Select(p => p.MediaItemId).Distinct().ToList());
    }

    public async Task<List<int>> GetDistinctMediaItemIdsInFolders(
        List<int> folderIds,
        CancellationToken cancellationToken)
    {
        if (folderIds.Count == 0)
        {
            return [];
        }

        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return (await dbContext.Connection.QueryAsync<int>(
            @"SELECT DISTINCT COALESCE(mv.OtherVideoId, mv.MovieId, mv.EpisodeId, mv.MusicVideoId, mv.SongId, mv.ImageId) AS MediaItemId
              FROM MediaFile mf
              INNER JOIN MediaVersion mv ON mf.MediaVersionId = mv.Id
              WHERE mf.LibraryFolderId IN @folderIds",
            new { folderIds })).ToList();
    }

    public async Task<List<MovieMetadata>> GetMoviesForFolderCards(
        List<int> itemIds,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.MovieMetadata
            .AsNoTracking()
            .AsSplitQuery()
            .Where(mm => itemIds.Contains(mm.MovieId))
            .Include(mm => mm.Artwork)
            .Include(mm => mm.Movie)
                .ThenInclude(m => m.MediaVersions)
                .ThenInclude(mv => mv.MediaFiles)
            .OrderBy(mm => mm.SortTitle)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<EpisodeMetadata>> GetEpisodesForFolderCards(
        List<int> itemIds,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.EpisodeMetadata
            .AsNoTracking()
            .AsSplitQuery()
            .Where(em => itemIds.Contains(em.EpisodeId))
            .Include(em => em.Artwork)
            .Include(em => em.Directors)
            .Include(em => em.Writers)
            .Include(em => em.Episode)
                .ThenInclude(e => e.Season)
                .ThenInclude(s => s.Show)
                .ThenInclude(s => s.ShowMetadata)
            .Include(em => em.Episode)
                .ThenInclude(e => e.MediaVersions)
                .ThenInclude(mv => mv.MediaFiles)
            .OrderBy(em => em.Episode.Season.SeasonNumber)
            .ThenBy(em => em.EpisodeNumber)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<OtherVideoMetadata>> GetOtherVideosForFolderCards(
        List<int> itemIds,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.OtherVideoMetadata
            .AsNoTracking()
            .AsSplitQuery()
            .Where(ovm => itemIds.Contains(ovm.OtherVideoId))
            .Include(ovm => ovm.Artwork)
            .Include(ovm => ovm.OtherVideo)
                .ThenInclude(ov => ov.MediaVersions)
                .ThenInclude(mv => mv.MediaFiles)
            .OrderBy(ovm => ovm.SortTitle)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<MusicVideoMetadata>> GetMusicVideosForFolderCards(
        List<int> itemIds,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.MusicVideoMetadata
            .AsNoTracking()
            .AsSplitQuery()
            .Where(mvm => itemIds.Contains(mvm.MusicVideoId))
            .Include(mvm => mvm.Artwork)
            .Include(mvm => mvm.MusicVideo)
                .ThenInclude(mv => mv.Artist)
                .ThenInclude(a => a.ArtistMetadata)
            .Include(mvm => mvm.MusicVideo)
                .ThenInclude(mv => mv.MediaVersions)
                .ThenInclude(mv => mv.MediaFiles)
            .OrderBy(mvm => mvm.SortTitle)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<SongMetadata>> GetSongsForFolderCards(
        List<int> itemIds,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.SongMetadata
            .AsNoTracking()
            .AsSplitQuery()
            .Where(sm => itemIds.Contains(sm.SongId))
            .Include(sm => sm.Artwork)
            .Include(sm => sm.Song)
                .ThenInclude(s => s.MediaVersions)
                .ThenInclude(mv => mv.MediaFiles)
            .OrderBy(sm => sm.SortTitle)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<ImageMetadata>> GetImagesForFolderCards(
        List<int> itemIds,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.ImageMetadata
            .AsNoTracking()
            .AsSplitQuery()
            .Where(im => itemIds.Contains(im.ImageId))
            .Include(im => im.Artwork)
            .Include(im => im.Image)
                .ThenInclude(i => i.MediaVersions)
                .ThenInclude(mv => mv.MediaFiles)
            .OrderBy(im => im.SortTitle)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<string>> GetLibraryPathStrings(int libraryId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.LibraryPaths
            .AsNoTracking()
            .Where(lp => lp.LibraryId == libraryId)
            .Select(lp => lp.Path)
            .ToListAsync(cancellationToken);
    }
}
