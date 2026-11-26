using System.IO.Abstractions;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.FFmpeg;
using ErsatzTV.Core.FFmpeg.Engine;
using ErsatzTV.Core.Interfaces.FFmpeg;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Troubleshooting;
using Microsoft.Extensions.Logging;

namespace ErsatzTV.Application.Streaming;

public class GetMusicVideoCreditsByPlayoutItemIdHandler(
    IPlayoutRepository playoutRepository,
    IMusicVideoCreditsGenerator musicVideoCreditsGenerator,
    ITroubleshootingPlayoutItemStore troubleshootingPlayoutItemStore,
    IFileSystem fileSystem,
    ILogger<GetMusicVideoCreditsByPlayoutItemIdHandler> logger)
    : IRequestHandler<GetMusicVideoCreditsByPlayoutItemId, Option<string>>
{
    public async Task<Option<string>> Handle(
        GetMusicVideoCreditsByPlayoutItemId request,
        CancellationToken cancellationToken)
    {
        if (request.PlayoutItemId == MusicVideoCreditsSubtitle.TroubleshootingPlayoutItemId)
        {
            foreach (TroubleshootingPlayoutItem item in troubleshootingPlayoutItemStore.Current())
            {
                if (item.PlayoutItem.MediaItem is not MusicVideo musicVideo)
                {
                    return None;
                }

                Option<string> maybePath = await Generate(musicVideo, item.Channel, request.SeekToMs);
                foreach (string path in maybePath)
                {
                    fileSystem.File.Copy(
                        path,
                        Path.Combine(FileSystemLayout.TranscodeTroubleshootingFolder, "music-video-credits.ass"),
                        overwrite: true);
                }

                return maybePath;
            }

            return None;
        }

        Option<PlayoutItem> maybePlayoutItem = await playoutRepository
            .GetPlayoutItemForMusicVideoCredits(request.PlayoutItemId, cancellationToken);

        foreach (PlayoutItem playoutItem in maybePlayoutItem)
        {
            if (playoutItem.MediaItem is MusicVideo musicVideo)
            {
                return await Generate(musicVideo, playoutItem.Playout.Channel, request.SeekToMs);
            }
        }

        return None;
    }

    private async Task<Option<string>> Generate(MusicVideo musicVideo, Channel channel, Option<long> seekToMs)
    {
        logger.LogDebug("Generating default music video credits for {Title}", musicVideo.MusicVideoMetadata?.HeadOrNone().Map(m => m.Title).IfNone(string.Empty));
        Option<Subtitle> maybeSubtitle = await musicVideoCreditsGenerator.GenerateCreditsSubtitle(
            musicVideo,
            channel.FFmpegProfile);
        return maybeSubtitle.Map(s => s.Path);
    }
}
