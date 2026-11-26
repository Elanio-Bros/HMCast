using Dapper;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Errors;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Metadata;
using ErsatzTV.Infrastructure.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ErsatzTV.Infrastructure.Data.Repositories;

public class ImageRepository : IImageRepository
{
    private readonly IDbContextFactory<TvContext> _dbContextFactory;
    private readonly ILogger<ImageRepository> _logger;

    public ImageRepository(IDbContextFactory<TvContext> dbContextFactory, ILogger<ImageRepository> logger)
    {
        _dbContextFactory = dbContextFactory;
        _logger = logger;
    }

    public async Task<Either<BaseError, MediaItemScanResult<Image>>> GetOrAdd(
        LibraryPath libraryPath,
        LibraryFolder libraryFolder,
        string path,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        Option<Image> maybeExisting = await dbContext.Images
            .AsNoTracking()
            .Include(i => i.ImageMetadata)
            .ThenInclude(ovm => ovm.Genres)
            .Include(i => i.ImageMetadata)
            .ThenInclude(ovm => ovm.Tags)
            .Include(i => i.ImageMetadata)
            .ThenInclude(ovm => ovm.Studios)
            .Include(i => i.ImageMetadata)
            .ThenInclude(ovm => ovm.Guids)
            .Include(i => i.ImageMetadata)
            .ThenInclude(ovm => ovm.Actors)
            .Include(i => i.ImageMetadata)
            .ThenInclude(ovm => ovm.Actors)
            .ThenInclude(a => a.Artwork)
            .Include(ov => ov.LibraryPath)
            .ThenInclude(lp => lp.Library)
            .Include(ov => ov.MediaVersions)
            .ThenInclude(ov => ov.MediaFiles)
            .Include(ov => ov.MediaVersions)
            .ThenInclude(ov => ov.Streams)
            .OrderBy(i => i.MediaVersions.First().MediaFiles.First().Path)
            .SingleOrDefaultAsync(i => i.MediaVersions.First().MediaFiles.First().Path == path, cancellationToken);

        return await maybeExisting.Match(
            mediaItem =>
                Right<BaseError, MediaItemScanResult<Image>>(
                    new MediaItemScanResult<Image>(mediaItem) { IsAdded = false }).AsTask(),
            async () => await AddImage(dbContext, libraryPath.Id, libraryFolder.Id, path, cancellationToken));
    }

    public async Task<IEnumerable<string>> FindImagePaths(LibraryPath libraryPath)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync();
        return await dbContext.Connection.QueryAsync<string>(
            @"SELECT MF.Path
                FROM MediaFile MF
                INNER JOIN MediaVersion MV on MF.MediaVersionId = MV.Id
                INNER JOIN Image O on MV.ImageId = O.Id
                INNER JOIN MediaItem MI on O.Id = MI.Id
                WHERE MI.LibraryPathId = @LibraryPathId",
            new { LibraryPathId = libraryPath.Id });
    }

    public async Task<List<int>> DeleteByPath(LibraryPath libraryPath, string path)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync();

        List<int> ids = await dbContext.Connection.QueryAsync<int>(
            @"SELECT O.Id
            FROM Image O
            INNER JOIN MediaItem MI on O.Id = MI.Id
            INNER JOIN MediaVersion MV on O.Id = MV.ImageId
            INNER JOIN MediaFile MF on MV.Id = MF.MediaVersionId
            WHERE MI.LibraryPathId = @LibraryPathId AND MF.Path = @Path",
            new { LibraryPathId = libraryPath.Id, Path = path }).Map(result => result.ToList());

        foreach (int otherVideoId in ids)
        {
            Image otherVideo = await dbContext.Images.FindAsync(otherVideoId);
            if (otherVideo != null)
            {
                dbContext.Images.Remove(otherVideo);
            }
        }

        await dbContext.SaveChangesAsync();

        return ids;
    }

    public async Task<bool> AddTag(ImageMetadata metadata, Tag tag)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync();
        return await dbContext.Connection.ExecuteAsync(
            "INSERT INTO Tag (Name, ImageMetadataId, ExternalCollectionId, ExternalTypeId) VALUES (@Name, @MetadataId, @ExternalCollectionId, @ExternalTypeId)",
            new { tag.Name, MetadataId = metadata.Id, tag.ExternalCollectionId, tag.ExternalTypeId }).Map(result => result > 0);
    }

    private async Task<Either<BaseError, MediaItemScanResult<Image>>> AddImage(
        TvContext dbContext,
        int libraryPathId,
        int libraryFolderId,
        string path,
        CancellationToken cancellationToken)
    {
        try
        {
            if (await MediaItemRepository.MediaFileAlreadyExists(
                    path,
                    libraryPathId,
                    dbContext,
                    _logger,
                    cancellationToken))
            {
                return new MediaFileAlreadyExists();
            }

            var image = new Image
            {
                LibraryPathId = libraryPathId,
                MediaVersions =
                [
                    new MediaVersion
                    {
                        MediaFiles =
                        [
                            new MediaFile
                            {
                                Path = path, PathHash = PathUtils.GetPathHash(path), LibraryFolderId = libraryFolderId
                            }
                        ],
                        Streams = []
                    }
                ]
            };

            await dbContext.Images.AddAsync(image, cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
            await dbContext.Entry(image).Reference(m => m.LibraryPath).LoadAsync(cancellationToken);
            await dbContext.Entry(image.LibraryPath).Reference(lp => lp.Library).LoadAsync(cancellationToken);
            return new MediaItemScanResult<Image>(image) { IsAdded = true };
        }
        catch (Exception ex)
        {
            return BaseError.New(ex.Message);
        }
    }

    public async Task<List<ImageFolderInfo>> GetImageFolders(int? parentId, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        List<LibraryFolder> folders = await dbContext.LibraryFolders
            .AsNoTracking()
            .Include(lf => lf.ImageFolderDuration)
            .Filter(lf => lf.LibraryPath.Library.MediaKind == LibraryMediaKind.Images)
            .Filter(lf => lf.ParentId == parentId)
            .ToListAsync(cancellationToken);

        var result = new List<ImageFolderInfo>();

        foreach (LibraryFolder folder in folders)
        {
            int childCount = await dbContext.LibraryFolders
                .AsNoTracking()
                .CountAsync(lf => lf.ParentId == folder.Id, cancellationToken);

            int imageCount = await dbContext.MediaFiles
                .AsNoTracking()
                .CountAsync(mf => mf.Path.StartsWith(folder.Path), cancellationToken);

            result.Add(new ImageFolderInfo(folder, childCount, imageCount));
        }

        return result;
    }

    public async Task UpdateImageFolderDuration(
        int libraryFolderId,
        double? durationSeconds,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        if (durationSeconds is null)
        {
            await dbContext.ImageFolderDurations
                .Filter(ifd => ifd.LibraryFolderId == libraryFolderId)
                .ExecuteDeleteAsync(cancellationToken);
        }
        else
        {
            Option<ImageFolderDuration> maybeExisting = await dbContext.ImageFolderDurations
                .SelectOneAsync(ifd => ifd.LibraryFolderId, ifd => ifd.LibraryFolderId == libraryFolderId, cancellationToken);

            if (maybeExisting.IsNone)
            {
                var entry = new ImageFolderDuration
                {
                    LibraryFolderId = libraryFolderId
                };

                maybeExisting = entry;

                await dbContext.ImageFolderDurations.AddAsync(entry, cancellationToken);
            }

            foreach (ImageFolderDuration existing in maybeExisting)
            {
                existing.DurationSeconds = durationSeconds.Value;
                await dbContext.SaveChangesAsync(cancellationToken);
            }
        }

        Option<LibraryFolder> maybeFolder = await dbContext.LibraryFolders
            .AsNoTracking()
            .Include(lf => lf.ImageFolderDuration)
            .SelectOneAsync(lf => lf.Id, lf => lf.Id == libraryFolderId, cancellationToken);

        var queue = new Queue<(LibraryFolder LibraryFolder, double? ParentDuration)>();
        foreach (LibraryFolder libraryFolder in maybeFolder)
        {
            LibraryFolder currentFolder = libraryFolder;

            double? resolvedDuration = currentFolder.ImageFolderDuration?.DurationSeconds;
            while (resolvedDuration is null && currentFolder?.ParentId is not null)
            {
                Option<LibraryFolder> maybeParent = await dbContext.LibraryFolders
                    .AsNoTracking()
                    .Include(lf => lf.ImageFolderDuration)
                    .SelectOneAsync(lf => lf.Id, lf => lf.Id == currentFolder.ParentId, cancellationToken);

                if (maybeParent.IsNone)
                {
                    currentFolder = null;
                }

                foreach (LibraryFolder parent in maybeParent)
                {
                    currentFolder = parent;
                    resolvedDuration = currentFolder.ImageFolderDuration?.DurationSeconds;
                }
            }

            queue.Enqueue((libraryFolder, resolvedDuration));
        }

        while (queue.Count > 0)
        {
            (LibraryFolder currentFolder, double? parentDuration) = queue.Dequeue();
            double? effectiveDuration = currentFolder.ImageFolderDuration?.DurationSeconds ?? parentDuration;

            await dbContext.ImageMetadata
                .Filter(im =>
                    im.Image.MediaVersions.Any(mv => mv.MediaFiles.Any(mf => mf.LibraryFolderId == currentFolder.Id)))
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(im => im.DurationSeconds, effectiveDuration),
                    cancellationToken);

            List<LibraryFolder> children = await dbContext.LibraryFolders
                .AsNoTracking()
                .Filter(lf => lf.ParentId == currentFolder.Id)
                .Include(lf => lf.ImageFolderDuration)
                .ToListAsync(cancellationToken);

            foreach (LibraryFolder child in children)
            {
                queue.Enqueue((child, effectiveDuration));
            }
        }
    }
}
