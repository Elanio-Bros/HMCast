using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.MediaCollections;

public class ReplacePlaylistItemsHandler(IMediaCollectionRepository mediaCollectionRepository)
    : IRequestHandler<ReplacePlaylistItems, Either<BaseError, List<PlaylistItemViewModel>>>
{
    public async Task<Either<BaseError, List<PlaylistItemViewModel>>> Handle(
        ReplacePlaylistItems request,
        CancellationToken cancellationToken)
    {
        Validation<BaseError, Unit> validation = CollectionTypesMustBeValid(request);
        if (validation.IsFail)
        {
            return validation.FailToSeq().Head();
        }

        var ordered = request.Items.OrderBy(i => i.Index).ToList();
        var items = ordered.Select((item, idx) => BuildItem(request.PlaylistId, idx, item)).ToList();

        Either<BaseError, List<PlaylistItem>> result = await mediaCollectionRepository.ReplacePlaylistItems(
            request.PlaylistId,
            request.Name,
            items,
            cancellationToken);

        return result.Map(list => list.Map(Mapper.ProjectToViewModel).ToList());
    }

    private static PlaylistItem BuildItem(int playlistId, int index, ReplacePlaylistItem item) =>
        new()
        {
            PlaylistId = playlistId,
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

    private static Validation<BaseError, Unit> CollectionTypesMustBeValid(
        ReplacePlaylistItems request) =>
        request.Items.Map(CollectionTypeMustBeValid).Sequence().Map(_ => Unit.Default);

    private static Validation<BaseError, Unit> CollectionTypeMustBeValid(
        ReplacePlaylistItem item)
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

        return Unit.Default;
    }
}
