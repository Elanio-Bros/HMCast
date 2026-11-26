using System.IO.Abstractions;
using ErsatzTV.Application.Streaming;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Errors;
using ErsatzTV.Core.Extensions;
using ErsatzTV.Core.Interfaces.Emby;
using ErsatzTV.Core.Interfaces.Jellyfin;
using ErsatzTV.Core.Interfaces.Plex;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Security;

namespace ErsatzTV.Application.Troubleshooting;

public abstract class TroubleshootingHandlerBase(
    ITroubleshootingRepository troubleshootingRepository,
    IPlexPathReplacementService plexPathReplacementService,
    IJellyfinPathReplacementService jellyfinPathReplacementService,
    IEmbyPathReplacementService embyPathReplacementService,
    IFileSystem fileSystem,
    IConfigElementRepository configElementRepository)
    : NextChannelHandlerBase(fileSystem, configElementRepository)
{
    private readonly IFileSystem _fileSystem = fileSystem;

    protected ITroubleshootingRepository TroubleshootingRepository => troubleshootingRepository;

    protected async Task<Validation<BaseError, MediaItem>> MediaItemMustExist(
        int mediaItemId,
        CancellationToken cancellationToken) =>
        (await troubleshootingRepository.GetMediaItemForTroubleshooting(mediaItemId, cancellationToken))
        .ToValidation<BaseError>(new UnableToLocatePlayoutItem());

    protected Task<Validation<BaseError, string>> FFmpegPathMustExist(
        CancellationToken cancellationToken) =>
        ConfigElementRepository.GetValue<string>(ConfigElementKey.FFmpegPath, cancellationToken)
            .FilterT(File.Exists)
            .Map(maybePath => maybePath.ToValidation<BaseError>("FFmpeg path does not exist on filesystem"));

    protected Task<string> GetLocalPath(MediaItem mediaItem, CancellationToken cancellationToken) =>
        mediaItem.GetLocalPath(
            plexPathReplacementService,
            jellyfinPathReplacementService,
            embyPathReplacementService,
            cancellationToken);

    protected async Task<string> GetMediaItemPath(
        MediaItem mediaItem,
        CancellationToken cancellationToken)
    {
        string path = await GetLocalPath(mediaItem, cancellationToken);

        DateTimeOffset exp = DateTimeOffset.Now + TimeSpan.FromMinutes(15);

        // check filesystem first
        if (_fileSystem.File.Exists(path))
        {
            if (mediaItem is RemoteStream remoteStream)
            {
                string sig = InternalUrlSigner.Sign(
                    exp,
                    "remote-stream",
                    $"{remoteStream.Id}");

                path = !string.IsNullOrWhiteSpace(remoteStream.Url)
                    ? remoteStream.Url
                    : $"http://localhost:{Settings.StreamingPort}/internal/ffmpeg/remote-stream/{remoteStream.Id}?exp={exp.ToUnixTimeSeconds()}&sig={sig}";
            }

            return path;
        }

        // attempt to remotely stream plex
        MediaFile file = mediaItem.GetHeadVersion().MediaFiles.Head();
        switch (file)
        {
            case PlexMediaFile pmf:
                Option<int> maybeId = await troubleshootingRepository.GetPlexMediaSourceIdForLibraryPath(mediaItem.LibraryPathId);

                foreach (int plexMediaSourceId in maybeId)
                {
                    string sig = InternalUrlSigner.Sign(
                        exp,
                        "plex",
                        $"{plexMediaSourceId}",
                        $"{pmf.Key}");

                    return $"http://localhost:{Settings.StreamingPort}/internal/media/plex/{plexMediaSourceId}/{pmf.Key}?exp={exp.ToUnixTimeSeconds()}&sig={sig}";
                }

                break;
        }

        // attempt to remotely stream jellyfin
        Option<string> jellyfinItemId = mediaItem switch
        {
            JellyfinEpisode e => e.ItemId,
            JellyfinMovie m => m.ItemId,
            _ => None
        };

        foreach (string itemId in jellyfinItemId)
        {
            string sig = InternalUrlSigner.Sign(exp, "jellyfin", $"{itemId}");
            return $"http://localhost:{Settings.StreamingPort}/internal/media/jellyfin/{itemId}?exp={exp.ToUnixTimeSeconds()}&sig={sig}";
        }

        // attempt to remotely stream emby
        Option<string> embyItemId = mediaItem switch
        {
            EmbyEpisode e => e.ItemId,
            EmbyMovie m => m.ItemId,
            _ => None
        };

        foreach (string itemId in embyItemId)
        {
            string sig = InternalUrlSigner.Sign(exp, "emby", $"{itemId}");
            return $"http://localhost:{Settings.StreamingPort}/internal/media/emby/{itemId}?exp={exp.ToUnixTimeSeconds()}&sig={sig}";
        }

        return null;
    }
}
