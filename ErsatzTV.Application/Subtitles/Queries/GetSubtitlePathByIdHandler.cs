using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Jellyfin;
using ErsatzTV.Core.Security;

namespace ErsatzTV.Application.Subtitles.Queries;

public class GetSubtitlePathByIdHandler(ISubtitleRepository subtitleRepository)
    : IRequestHandler<GetSubtitlePathById, Either<BaseError, SubtitlePathAndCodec>>
{
    public async Task<Either<BaseError, SubtitlePathAndCodec>> Handle(
        GetSubtitlePathById request,
        CancellationToken cancellationToken)
    {
        Option<Subtitle> maybeSubtitle = await subtitleRepository.GetById(request.Id, cancellationToken);

        foreach (var subtitle in maybeSubtitle)
        {
            if (subtitle is { SubtitleKind: SubtitleKind.Embedded, IsExtracted: true })
            {
                string path = Path.Combine(FileSystemLayout.SubtitleCacheFolder, subtitle.Path);
                return new SubtitlePathAndCodec(path, subtitle.Codec);
            }

            foreach (string plexUrl in await GetPlexUrl(request.Id, maybeSubtitle))
            {
                return new SubtitlePathAndCodec(plexUrl, subtitle.Codec);
            }

            foreach (string jellyfinUrl in await GetJellyfinUrl(request.Id, maybeSubtitle))
            {
                return new SubtitlePathAndCodec(jellyfinUrl, subtitle.Codec);
            }

            foreach (string embyUrl in await GetEmbyUrl(request.Id, maybeSubtitle))
            {
                return new SubtitlePathAndCodec(embyUrl, subtitle.Codec);
            }

            return new SubtitlePathAndCodec(subtitle.Path, subtitle.Codec);
        }

        return BaseError.New($"Unable to locate subtitle with id {request.Id}");
    }

    private async Task<Option<string>> GetPlexUrl(
        int subtitleId,
        Option<Subtitle> maybeSubtitle)
    {
        Option<int> maybePlexId = await subtitleRepository.GetPlexMediaSourceIdForSubtitle(subtitleId);

        foreach (int plexMediaSourceId in maybePlexId)
        {
            foreach (string subtitlePath in maybeSubtitle.Map(s => s.Path))
            {
                DateTimeOffset exp = DateTimeOffset.Now + TimeSpan.FromHours(1);

                string sig = InternalUrlSigner.Sign(
                    exp,
                    "plex",
                    $"{plexMediaSourceId}",
                    subtitlePath);

                return $"http://localhost:{Settings.StreamingPort}/internal/media/plex/{plexMediaSourceId}/{subtitlePath}?exp={exp.ToUnixTimeSeconds()}&sig={sig}";
            }
        }

        return Option<string>.None;
    }

    private async Task<Option<string>> GetJellyfinUrl(
        int subtitleId,
        Option<Subtitle> maybeSubtitle)
    {
        Option<string> maybeJellyfinId = await subtitleRepository.GetJellyfinItemIdForSubtitle(subtitleId);

        foreach (string jellyfinItemId in maybeJellyfinId)
        {
            foreach (Subtitle subtitle in maybeSubtitle)
            {
                int index = subtitle.StreamIndex - JellyfinStream.ExternalStreamOffset;
                string extension = Subtitle.ExtensionForCodec(subtitle.Codec);
                var subtitlePath =
                    $"Videos/{jellyfinItemId}/{jellyfinItemId}/Subtitles/{index}/{index}/Stream.{extension}";

                DateTimeOffset exp = DateTimeOffset.Now + TimeSpan.FromHours(1);

                string sig = InternalUrlSigner.Sign(exp, "jellyfin", subtitlePath);

                return $"http://localhost:{Settings.StreamingPort}/internal/media/jellyfin/{subtitlePath}?exp={exp.ToUnixTimeSeconds()}&sig={sig}";
            }
        }

        return Option<string>.None;
    }

    private async Task<Option<string>> GetEmbyUrl(
        int subtitleId,
        Option<Subtitle> maybeSubtitle)
    {
        Option<string> maybeEmbyId = await subtitleRepository.GetEmbyItemIdForSubtitle(subtitleId);

        foreach (string embyItemId in maybeEmbyId)
        {
            foreach (Subtitle subtitle in maybeSubtitle)
            {
                string extension = Subtitle.ExtensionForCodec(subtitle.Codec);
                var subtitlePath =
                    $"Videos/{embyItemId}/{subtitle.Path}/Subtitles/{subtitle.StreamIndex}/Stream.{extension}";

                DateTimeOffset exp = DateTimeOffset.Now + TimeSpan.FromHours(1);

                string sig = InternalUrlSigner.Sign(exp, "emby", subtitlePath);

                return $"http://localhost:{Settings.StreamingPort}/internal/media/emby/{subtitlePath}?exp={exp.ToUnixTimeSeconds()}&sig={sig}";
            }
        }

        return Option<string>.None;
    }
}
