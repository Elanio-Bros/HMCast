using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO.Abstractions;
using System.Security.Cryptography;
using System.Text;
using CliWrap;
using CliWrap.Buffered;
using CliWrap.Builders;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Extensions;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Security;
using Humanizer;
using Microsoft.Extensions.Logging;

namespace ErsatzTV.Application.Subtitles;

[SuppressMessage("Security", "CA5351:Do Not Use Broken Cryptographic Algorithms")]
public abstract class ExtractEmbeddedSubtitlesHandlerBase(
    IConfigElementRepository configElementRepository,
    ISubtitleRepository subtitleRepository,
    IFileSystem fileSystem,
    ILogger logger)
{
    protected IConfigElementRepository ConfigElementRepository => configElementRepository;
    protected ISubtitleRepository SubtitleRepository => subtitleRepository;
    protected Task<Validation<BaseError, string>> FFmpegPathMustExist(
        CancellationToken cancellationToken) =>
        configElementRepository.GetValue<string>(ConfigElementKey.FFmpegPath, cancellationToken)
            .FilterT(File.Exists)
            .Map(maybePath => maybePath.ToValidation<BaseError>("FFmpeg path does not exist on filesystem"));

    protected Task<List<int>> GetMediaItemIdsWithTextSubtitles(
        List<int> mediaItemIds,
        CancellationToken cancellationToken) =>
        subtitleRepository.GetMediaItemIdsWithTextSubtitles(mediaItemIds, cancellationToken);

    protected async Task<bool> ExtractSubtitles(
        int mediaItemId,
        string ffmpegPath,
        CancellationToken cancellationToken)
    {
        bool extractedAnything = false;

        foreach (MediaItem mediaItem in await subtitleRepository.GetMediaItemWithSubtitles(mediaItemId, cancellationToken))
        {
            foreach (List<Subtitle> allSubtitles in GetSubtitles(mediaItem))
            {
                var sw = Stopwatch.StartNew();

                var subtitlesToExtract = new List<SubtitleToExtract>();

                // find each subtitle that needs extraction
                IEnumerable<Subtitle> subtitles = allSubtitles
                    .Filter(s => s.SubtitleKind == SubtitleKind.Embedded)
                    .Filter(s => s.Codec != "hdmv_pgs_subtitle" && s.Codec != "dvd_subtitle" && s.Codec != "dvdsub" &&
                                 s.Codec != "vobsub" && s.Codec != "pgssub" && s.Codec != "pgs")
                    .Filter(s => !s.IsExtracted || string.IsNullOrWhiteSpace(s.Path) ||
                                 FileDoesntExist(mediaItem.Id, s));

                // find cache paths for each subtitle
                foreach (Subtitle subtitle in subtitles)
                {
                    Option<string> maybePath = GetRelativeOutputPath(mediaItem.Id, subtitle);
                    foreach (string path in maybePath)
                    {
                        subtitlesToExtract.Add(new SubtitleToExtract(subtitle, path));
                    }
                }

                if (subtitlesToExtract.Count == 0)
                {
                    continue;
                }

                string mediaItemPath = await GetMediaItemPath(mediaItem);

                ArgumentsBuilder args = new ArgumentsBuilder()
                    .Add("-nostdin")
                    .Add("-hide_banner")
                    .Add("-i").Add(mediaItemPath);

                var subtitleIndexes = allSubtitles
                    .Filter(s => s.SubtitleKind is SubtitleKind.Embedded)
                    .OrderBy(s => s.StreamIndex)
                    .Select(s => s.StreamIndex)
                    .ToList();

                foreach (SubtitleToExtract subtitle in subtitlesToExtract)
                {
                    string fullOutputPath = Path.Combine(FileSystemLayout.SubtitleCacheFolder, subtitle.OutputPath);
                    Directory.CreateDirectory(Path.GetDirectoryName(fullOutputPath));
                    if (fileSystem.File.Exists(fullOutputPath))
                    {
                        File.Delete(fullOutputPath);
                    }

                    args.Add("-map").Add($"0:s:{subtitleIndexes.IndexOf(subtitle.Subtitle.StreamIndex)}")
                        .Add("-c:s").Add(subtitle.Subtitle.Codec == "mov_text" ? "text" : "copy")
                        .Add(fullOutputPath);
                }

                BufferedCommandResult result = await Cli.Wrap(ffmpegPath)
                    .WithArguments(args.Build())
                    .WithValidation(CommandResultValidation.None)
                    .ExecuteBufferedAsync(cancellationToken);

                sw.Stop();

                if (result.ExitCode == 0)
                {
                    foreach (SubtitleToExtract subtitle in subtitlesToExtract)
                    {
                        string fullOutputPath = Path.Combine(
                            FileSystemLayout.SubtitleCacheFolder,
                            subtitle.OutputPath);
                        switch (await SubtitleNulBytes.StripOrDelete(
                                    fileSystem,
                                    fullOutputPath,
                                    logger,
                                    cancellationToken))
                        {
                            case SubtitleNulBytes.StripResult.Failed:
                                continue;
                            case SubtitleNulBytes.StripResult.Stripped:
                                logger.LogDebug(
                                    "Stripped NUL bytes from extracted subtitle {Path}",
                                    fullOutputPath);
                                break;
                        }

                        await subtitleRepository.MarkSubtitleExtracted(subtitle.Subtitle.Id, subtitle.OutputPath);
                    }

                    logger.LogDebug(
                        "Successfully extracted {Count} subtitles in {Duration}",
                        subtitlesToExtract.Count,
                        sw.Elapsed.Humanize());

                    extractedAnything = true;
                }
                else
                {
                    logger.LogError(
                        "Failed to extract subtitles in {Duration}. {Error}",
                        sw.Elapsed.Humanize(),
                        result.StandardError);
                }
            }
        }

        return extractedAnything;
    }

    protected async Task<bool> ExtractFonts(
        int mediaItemId,
        string ffmpegPath,
        CancellationToken cancellationToken)
    {
        bool extractedAnything = false;

        foreach (MediaItem mediaItem in await subtitleRepository.GetMediaItemWithSubtitles(mediaItemId, cancellationToken))
        {
            MediaVersion headVersion = mediaItem.GetHeadVersion();
            var attachments = headVersion.Streams
                .Filter(s => s.MediaStreamKind == MediaStreamKind.Attachment)
                .OrderBy(s => s.Index)
                .ToList();

            for (var attachmentIndex = 0; attachmentIndex < attachments.Count; attachmentIndex++)
            {
                MediaStream fontStream = attachments[attachmentIndex];

                if (!(fontStream.MimeType ?? string.Empty).Contains("font") &&
                    !(fontStream.MimeType ?? string.Empty).Contains("opentype"))
                {
                    // not a font
                    continue;
                }

                string fullOutputPath = Path.Combine(FileSystemLayout.FontsCacheFolder, fontStream.FileName);
                if (fileSystem.File.Exists(fullOutputPath))
                {
                    // already extracted
                    continue;
                }

                string mediaItemPath = await GetMediaItemPath(mediaItem);

                var arguments =
                    $"-nostdin -hide_banner -dump_attachment:t:{attachmentIndex} \"\" -i \"{mediaItemPath}\" -y";

                BufferedCommandResult result = await Cli.Wrap(ffmpegPath)
                    .WithWorkingDirectory(FileSystemLayout.FontsCacheFolder)
                    .WithArguments(arguments)
                    .WithValidation(CommandResultValidation.None)
                    .ExecuteBufferedAsync(cancellationToken);

                // ffmpeg seems to return exit code 1 in all cases when dumping an attachment
                // so ignore it and check success a different way
                if (fileSystem.File.Exists(fullOutputPath))
                {
                    logger.LogDebug("Successfully extracted font {Font}", fontStream.FileName);
                    extractedAnything = true;
                }
                else
                {
                    logger.LogError(
                        "Failed to extract attached font {Font}. {Error}",
                        fontStream.FileName,
                        result.StandardError);
                }
            }
        }

        return extractedAnything;
    }


    private async Task<string> GetMediaItemPath(MediaItem mediaItem)
    {
        DateTimeOffset exp = DateTimeOffset.Now + TimeSpan.FromHours(1);

        MediaVersion version = mediaItem.GetHeadVersion();

        MediaFile file = version.MediaFiles.Head();
        switch (file)
        {
            case PlexMediaFile pmf:
                Option<int> maybeId = await subtitleRepository.GetPlexMediaSourceIdForLibraryPath(mediaItem.LibraryPathId);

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

        switch (mediaItem)
        {
            case JellyfinMovie jellyfinMovie:
            {
                string sig = InternalUrlSigner.Sign(exp, "jellyfin", $"{jellyfinMovie.ItemId}");
                return $"http://localhost:{Settings.StreamingPort}/internal/media/jellyfin/{jellyfinMovie.ItemId}?exp={exp.ToUnixTimeSeconds()}&sig={sig}";
            }
            case JellyfinEpisode jellyfinEpisode:
            {
                string sig = InternalUrlSigner.Sign(exp, "jellyfin", $"{jellyfinEpisode.ItemId}");
                return $"http://localhost:{Settings.StreamingPort}/internal/media/jellyfin/{jellyfinEpisode.ItemId}?exp={exp.ToUnixTimeSeconds()}&sig={sig}";
            }
            case EmbyMovie embyMovie:
            {
                string sig = InternalUrlSigner.Sign(exp, "emby", $"{embyMovie.ItemId}");
                return $"http://localhost:{Settings.StreamingPort}/internal/media/emby/{embyMovie.ItemId}?exp={exp.ToUnixTimeSeconds()}&sig={sig}";
            }
            case EmbyEpisode embyEpisode:
            {
                string sig = InternalUrlSigner.Sign(exp, "emby", $"{embyEpisode.ItemId}");
                return $"http://localhost:{Settings.StreamingPort}/internal/media/emby/{embyEpisode.ItemId}?exp={exp.ToUnixTimeSeconds()}&sig={sig}";
            }
            default:
                return file.Path;
        }
    }

    private bool FileDoesntExist(int mediaItemId, Subtitle subtitle)
    {
        foreach (string path in GetRelativeOutputPath(mediaItemId, subtitle))
        {
            return !fileSystem.File.Exists(Path.Combine(FileSystemLayout.SubtitleCacheFolder, path));
        }

        return false;
    }

    private static Option<List<Subtitle>> GetSubtitles(MediaItem mediaItem) =>
        mediaItem switch
        {
            Episode e => e.EpisodeMetadata.Head().Subtitles,
            Movie m => m.MovieMetadata.Head().Subtitles,
            MusicVideo mv => mv.MusicVideoMetadata.Head().Subtitles,
            OtherVideo ov => ov.OtherVideoMetadata.Head().Subtitles,
            _ => None
        };

    private static Option<string> GetRelativeOutputPath(int mediaItemId, Subtitle subtitle)
    {
        string name = GetStringHash($"{mediaItemId}_{subtitle.StreamIndex}_{subtitle.Codec}");
        string subfolder = name[..2];
        string subfolder2 = name[2..4];

        string nameWithExtension = subtitle.Codec switch
        {
            "subrip" or "srt" => $"{name}.srt",
            "ass" => $"{name}.ass",
            "webvtt" => $"{name}.vtt",
            "mov_text" => $"{name}.srt",
            _ => string.Empty
        };

        if (string.IsNullOrWhiteSpace(nameWithExtension))
        {
            return None;
        }

        return Path.Combine(subfolder, subfolder2, nameWithExtension);
    }

    private static string GetStringHash(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        byte[] textData = Encoding.UTF8.GetBytes(text);
        byte[] hash = MD5.HashData(textData);
        return Convert.ToHexString(hash);
    }

    private sealed record SubtitleToExtract(Subtitle Subtitle, string OutputPath);
}
