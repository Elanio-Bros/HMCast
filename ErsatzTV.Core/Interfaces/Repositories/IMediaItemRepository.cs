using System.Collections.Immutable;
using System.Globalization;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Metadata;

namespace ErsatzTV.Core.Interfaces.Repositories;

public interface IMediaItemRepository
{
    Task<List<CultureInfo>> GetAllKnownCultures();
    Task<List<LanguageCodeAndName>> GetAllLanguageCodesAndNames();
    Task<List<int>> FlagFileNotFound(LibraryPath libraryPath, string path);
    Task<Unit> FlagNormal(MediaItem mediaItem);
    Task<Either<BaseError, Unit>> DeleteItems(List<int> mediaItemIds);
    Task<ImmutableHashSet<string>> GetAllTrashedItems(LibraryPath libraryPath);
    Task SetInterlacedRatio(MediaItem mediaItem, double interlacedRatio);
    Task DeleteOrphanedSubtitles(CancellationToken cancellationToken);
    Task<Either<BaseError, Unit>> AddMediaSkip(
        int mediaItemId,
        TimeSpan start,
        TimeSpan endTime,
        MediaSkipKind kind,
        MediaSkipSource source,
        CancellationToken cancellationToken);
    Task<Option<MediaItem>> GetWithMediaFilesForSkipAnalysis(int mediaItemId, CancellationToken cancellationToken);
    Task BulkUpdateMediaSkips(
        List<int> mediaItemIds,
        TimeSpan? introDuration,
        TimeSpan? finishDuration,
        CancellationToken cancellationToken);
    Task<Either<BaseError, Unit>> CopyMediaSkipsToItems(
        int sourceMediaItemId,
        List<int> selectedSkipIds,
        List<int> targetMediaItemIds,
        CancellationToken cancellationToken);
    Task RemoveMediaSkip(int mediaSkipId, CancellationToken cancellationToken);
    Task RemoveMediaSkips(List<int> mediaSkipIds, CancellationToken cancellationToken);
    Task<Either<BaseError, Unit>> UpdateMediaSkips(
        int mediaItemId,
        IEnumerable<(TimeSpan Start, TimeSpan End, MediaSkipKind Kind)> skips,
        CancellationToken cancellationToken);
    Task<Either<BaseError, Unit>> UpdateSingleMediaSkip(
        int mediaSkipId,
        TimeSpan start,
        TimeSpan endTime,
        MediaSkipKind kind,
        CancellationToken cancellationToken);
    Task<Either<BaseError, Unit>> UpdateBasicMetadata(
        int mediaItemId,
        string title,
        string sortTitle,
        string originalTitle,
        int? year,
        string contentRating,
        string plot,
        CancellationToken cancellationToken);
    Task UpdateFlags(
        List<int> mediaItemIds,
        bool showIntro,
        bool showFinish,
        bool showPreview,
        bool showRecap,
        bool showCut,
        CancellationToken cancellationToken);
    Task<Option<MediaItem>> GetForFilterDetails(int mediaItemId, CancellationToken cancellationToken);
    Task<Option<MediaItem>> GetForInfo(int mediaItemId, CancellationToken cancellationToken);
    Task<List<MediaSkip>> GetMediaSkips(int mediaItemId, CancellationToken cancellationToken);
}
