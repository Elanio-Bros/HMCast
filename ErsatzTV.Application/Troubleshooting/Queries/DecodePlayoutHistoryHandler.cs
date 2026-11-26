using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using Newtonsoft.Json;

namespace ErsatzTV.Application.Troubleshooting.Queries;

public class DecodePlayoutHistoryHandler(ITroubleshootingRepository troubleshootingRepository)
    : IRequestHandler<DecodePlayoutHistory, PlayoutHistoryDetailsViewModel>
{
    public async Task<PlayoutHistoryDetailsViewModel> Handle(
        DecodePlayoutHistory request,
        CancellationToken cancellationToken)
    {
        var decodedKey = JsonConvert.DeserializeObject<PlayoutHistoryKey>(request.PlayoutHistory.Key);

        PlaybackOrder playbackOrder = decodedKey.PlaybackOrder ?? PlaybackOrder.None;
        CollectionType collectionType = decodedKey.CollectionType ?? CollectionType.Collection;

        string name = string.Empty;

        switch (collectionType)
        {
            case CollectionType.Collection:
                name = await troubleshootingRepository.GetCollectionName(
                    decodedKey.CollectionId ?? 0,
                    cancellationToken);
                break;
            case CollectionType.SmartCollection:
                name = await troubleshootingRepository.GetSmartCollectionName(
                    decodedKey.SmartCollectionId ?? 0,
                    cancellationToken);
                break;
        }

        string mediaItemType = string.Empty;
        string mediaItemTitle = string.Empty;

        Details details = JsonConvert.DeserializeObject<Details>(request.PlayoutHistory.Details);
        if (details?.MediaItemId != null)
        {
            Option<MediaItem> maybeMediaItem = await troubleshootingRepository.GetMediaItemForPlayoutHistory(
                details.MediaItemId.Value,
                cancellationToken);

            foreach (var mediaItem in maybeMediaItem)
            {
                mediaItemType = mediaItem switch
                {
                    Episode => "Episode",
                    Movie => "Movie",
                    MusicVideo => "Music Video",
                    OtherVideo => "Other Video",
                    Song => "Song",
                    Image => "Image",
                    RemoteStream => "Remote Stream",
                    _ => $"Unknown ({mediaItem.GetType().Name})"
                };

                mediaItemTitle = Playouts.Mapper.GetDisplayTitle(mediaItem, Option<string>.None);
            }
        }

        return new PlayoutHistoryDetailsViewModel(playbackOrder, collectionType, name, mediaItemType, mediaItemTitle);
    }

    private sealed record PlayoutHistoryKey(
        PlaybackOrder? PlaybackOrder,
        CollectionType? CollectionType,
        int? CollectionId,
        int? SmartCollectionId);

    private sealed record Details(int? MediaItemId);
}
