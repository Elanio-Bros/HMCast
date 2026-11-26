using System.IO.Abstractions;
using System.Threading.Channels;
using ErsatzTV.Application.Maintenance;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using Microsoft.Extensions.Logging;

namespace ErsatzTV.Application.Subtitles;

public class ExtractEmbeddedShowSubtitlesHandler(
    ChannelWriter<IBackgroundServiceRequest> workerChannel,
    IConfigElementRepository configElementRepository,
    ISubtitleRepository subtitleRepository,
    IFileSystem fileSystem,
    ILogger<ExtractEmbeddedSubtitlesHandler> logger)
    : ExtractEmbeddedSubtitlesHandlerBase(configElementRepository, subtitleRepository, fileSystem, logger),
        IRequestHandler<ExtractEmbeddedShowSubtitles, Option<BaseError>>
{
    public async Task<Option<BaseError>> Handle(
        ExtractEmbeddedShowSubtitles request,
        CancellationToken cancellationToken)
    {
        Validation<BaseError, string> validation = await FFmpegPathMustExist(cancellationToken);
        return await validation.Match(
            async ffmpegPath =>
            {
                Option<BaseError> result = await ExtractAll(request, ffmpegPath, cancellationToken);
                await workerChannel.WriteAsync(new ReleaseMemory(false), cancellationToken);
                return result;
            },
            error => Task.FromResult<Option<BaseError>>(error.Join()));
    }

    private async Task<Option<BaseError>> ExtractAll(
        ExtractEmbeddedShowSubtitles request,
        string ffmpegPath,
        CancellationToken cancellationToken)
    {
        try
        {
            bool useEmbeddedSubtitles = await ConfigElementRepository
                .GetValue<bool>(ConfigElementKey.FFmpegUseEmbeddedSubtitles, cancellationToken)
                .IfNoneAsync(true);

            if (!useEmbeddedSubtitles)
            {
                return Option<BaseError>.None;
            }

            bool extractEmbeddedSubtitles = await ConfigElementRepository
                .GetValue<bool>(ConfigElementKey.FFmpegExtractEmbeddedSubtitles, cancellationToken)
                .IfNoneAsync(false);

            if (!extractEmbeddedSubtitles)
            {
                return Option<BaseError>.None;
            }

            Option<string> maybeShowTitle = await SubtitleRepository.GetShowTitle(request.ShowId, cancellationToken);
            foreach (string showTitle in maybeShowTitle)
            {
                logger.LogDebug("Checking show {ShowTitle} for text subtitles to extract", showTitle);

                // check for episodes with not-extracted subtitles
                List<int> episodeIds = await SubtitleRepository.GetShowEpisodeIdsWithPendingSubtitles(request.ShowId);

                // filter for items with text subtitles or font attachments
                List<int> episodeIdsWithTextSubtitles =
                    await GetMediaItemIdsWithTextSubtitles(episodeIds, cancellationToken);

                logger.LogDebug(
                    "Show {ShowTitle} has {EpisodeCount} episodes with text subtitles to extract",
                    showTitle,
                    episodeIdsWithTextSubtitles.Count);

                for (var i = 0; i < episodeIdsWithTextSubtitles.Count; i++)
                {
                    logger.LogDebug(
                        "Extracting text subtitles for show {ShowTitle} - {Current} of {Total}",
                        showTitle,
                        i + 1,
                        episodeIdsWithTextSubtitles.Count);

                    if (cancellationToken.IsCancellationRequested)
                    {
                        return Option<BaseError>.None;
                    }

                    // extract subtitles and fonts for each item and update db
                    int mediaItemId = episodeIdsWithTextSubtitles[i];
                    await ExtractSubtitles(mediaItemId, ffmpegPath, cancellationToken);
                    await ExtractFonts(mediaItemId, ffmpegPath, cancellationToken);
                }

                logger.LogDebug("Done checking show {ShowTitle} for text subtitles to extract", showTitle);
            }
        }
        catch (Exception ex) when (ex is TaskCanceledException or OperationCanceledException)
        {
            // do nothing
        }

        return Option<BaseError>.None;
    }
}
