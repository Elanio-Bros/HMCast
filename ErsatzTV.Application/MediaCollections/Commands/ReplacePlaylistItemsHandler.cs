using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Infrastructure.Data;
using ErsatzTV.Infrastructure.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ErsatzTV.Application.MediaCollections;

public class ReplacePlaylistItemsHandler(IDbContextFactory<TvContext> dbContextFactory)
    : IRequestHandler<ReplacePlaylistItems, Either<BaseError, List<PlaylistItemViewModel>>>
{
    public async Task<Either<BaseError, List<PlaylistItemViewModel>>> Handle(
        ReplacePlaylistItems request,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        Validation<BaseError, Playlist> validation = await Validate(dbContext, request, cancellationToken);
        return await validation.Apply(ps => Persist(dbContext, request, ps, cancellationToken));
    }

    private static async Task<List<PlaylistItemViewModel>> Persist(
        TvContext dbContext,
        ReplacePlaylistItems request,
        Playlist playlist,
        CancellationToken cancellationToken)
    {
        playlist.Name = request.Name;

        dbContext.RemoveRange(playlist.Items);
        var ordered = request.Items.OrderBy(i => i.Index).ToList();
        playlist.Items = ordered.Select((item, idx) => BuildItem(playlist, idx, item)).ToList();

        await dbContext.SaveChangesAsync(cancellationToken);

        List<PlaylistItem> allItems = await dbContext.PlaylistItems
            .AsNoTracking()
            .Where(i => i.PlaylistId == playlist.Id)
            .OrderBy(i => i.Index)
            .Include(i => i.Collection)
            .Include(i => i.SmartCollection)
            .Include(i => i.Commercials)
                .ThenInclude(c => c.CommercialPreset)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Season).SeasonMetadata)
            .ThenInclude(sm => sm.Artwork)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Season).Show)
            .ThenInclude(s => s.ShowMetadata)
            .ThenInclude(sm => sm.Artwork)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Show).ShowMetadata)
            .ThenInclude(sm => sm.Artwork)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Artist).ArtistMetadata)
            .ThenInclude(am => am.Artwork)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Movie).MovieMetadata)
            .ThenInclude(mm => mm.Artwork)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Episode).EpisodeMetadata)
            .ThenInclude(mm => mm.Artwork)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Episode).Season)
            .ThenInclude(s => s.Show)
            .ThenInclude(s => s.ShowMetadata)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as MusicVideo).MusicVideoMetadata)
            .ThenInclude(mm => mm.Artwork)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as MusicVideo).Artist)
            .ThenInclude(a => a.ArtistMetadata)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as OtherVideo).OtherVideoMetadata)
            .ThenInclude(mm => mm.Artwork)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Song).SongMetadata)
            .ThenInclude(mm => mm.Artwork)
            .Include(i => i.MediaItem)
            .ThenInclude(i => (i as Image).ImageMetadata)
            .ThenInclude(mm => mm.Artwork)
            .ToListAsync(cancellationToken);

        return allItems.Map(Mapper.ProjectToViewModel).ToList();
    }

    private static PlaylistItem BuildItem(Playlist playlist, int index, ReplacePlaylistItem item) =>
        new()
        {
            PlaylistId = playlist.Id,
            Index = index,
            CollectionType = item.CollectionType,
            CollectionId = item.CollectionId,
            SmartCollectionId = item.SmartCollectionId,
            MediaItemId = item.MediaItemId,
            PlaybackOrder = item.PlaybackOrder,
            Count = item.Count,
            PlayAll = item.PlayAll,
            IncludeInProgramGuide = item.IncludeInProgramGuide,
            IsRerun = item.IsRerun,
            RerunWindowDays = item.RerunWindowDays,
            Commercials = item.Commercials?.Select(c => new PlaylistItemCommercial
            {
                CommercialPresetId = c.CommercialPresetId,
                Placement = c.Placement
            }).ToList() ?? new List<PlaylistItemCommercial>()
        };

    private static Task<Validation<BaseError, Playlist>> Validate(
        TvContext dbContext,
        ReplacePlaylistItems request,
        CancellationToken cancellationToken) =>
        PlaylistMustExist(dbContext, request.PlaylistId, cancellationToken)
            .BindT(playlist => CollectionTypesMustBeValid(request, playlist));

    private static Task<Validation<BaseError, Playlist>> PlaylistMustExist(
        TvContext dbContext,
        int playlistId,
        CancellationToken cancellationToken) =>
        dbContext.Playlists
            .Include(b => b.Items)
                .ThenInclude(i => i.Commercials)
            .SelectOneAsync(b => b.Id, b => b.Id == playlistId, cancellationToken)
            .Map(o => o.ToValidation<BaseError>("[PlaylistId] does not exist."));

    private static Validation<BaseError, Playlist> CollectionTypesMustBeValid(
        ReplacePlaylistItems request,
        Playlist playlist) =>
        request.Items.Map(item => CollectionTypeMustBeValid(item, playlist)).Sequence().Map(_ => playlist);

    private static Validation<BaseError, Playlist> CollectionTypeMustBeValid(
        ReplacePlaylistItem item,
        Playlist playlist)
    {
        switch (item.CollectionType)
        {
            case CollectionType.Collection:
                if (item.CollectionId is null)
                {
                    return BaseError.New("[Collection] is required for collection type 'Collection'");
                }

                break;
            case CollectionType.TelevisionShow:
                if (item.MediaItemId is null)
                {
                    return BaseError.New("[MediaItem] is required for collection type 'TelevisionShow'");
                }

                break;
            case CollectionType.TelevisionSeason:
                if (item.MediaItemId is null)
                {
                    return BaseError.New("[MediaItem] is required for collection type 'TelevisionSeason'");
                }

                break;
            case CollectionType.Artist:
                if (item.MediaItemId is null)
                {
                    return BaseError.New("[MediaItem] is required for collection type 'Artist'");
                }

                break;
            case CollectionType.SmartCollection:
                if (item.SmartCollectionId is null)
                {
                    return BaseError.New("[SmartCollection] is required for collection type 'SmartCollection'");
                }

                break;
            case CollectionType.Movie:
            case CollectionType.Episode:
            case CollectionType.MusicVideo:
            case CollectionType.OtherVideo:
            case CollectionType.Song:
            case CollectionType.Image:
                if (item.MediaItemId is null)
                {
                    return BaseError.New($"[MediaItem] is required for type '{item.CollectionType}'");
                }

                break;
            case CollectionType.FakeCollection:
            default:
                return BaseError.New("[CollectionType] is invalid");
        }

        return playlist;
    }
}
