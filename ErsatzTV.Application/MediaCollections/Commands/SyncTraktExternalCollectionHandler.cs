using System.Text.RegularExpressions;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Trakt;
using ErsatzTV.Core.Trakt;
using Microsoft.Extensions.Logging;

namespace ErsatzTV.Application.MediaCollections;

public partial class SyncTraktExternalCollectionHandler(
    ITraktApiClient traktApiClient,
    IMediaCollectionRepository mediaCollectionRepository,
    ILogger<SyncTraktExternalCollectionHandler> logger)
    : IRequestHandler<SyncTraktExternalCollection, Either<BaseError, ExternalCollection>>
{
    public async Task<Either<BaseError, ExternalCollection>> Handle(
        SyncTraktExternalCollection request,
        CancellationToken cancellationToken)
    {
        Validation<BaseError, Parameters> validation = ValidateRequest(request);
        return await validation.Match(
            p => DoSync(p, request.SyncFrequencyHours, request.AutoSync, cancellationToken),
            error => Task.FromResult<Either<BaseError, ExternalCollection>>(error.Join()));
    }

    private static Validation<BaseError, Parameters> ValidateRequest(SyncTraktExternalCollection request)
    {
        if (!string.IsNullOrWhiteSpace(request.User) && !string.IsNullOrWhiteSpace(request.List))
        {
            return new Parameters(request.User, request.List);
        }

        if (string.IsNullOrWhiteSpace(request.TraktUrl))
        {
            return BaseError.New("Trakt URL or User and List must be provided.");
        }

        Match match = Uri.IsWellFormedUriString(request.TraktUrl, UriKind.Absolute)
            ? MatchTraktUrl(request.TraktUrl)
            : ShorthandTraktRegex().Match(request.TraktUrl);

        if (match.Success)
        {
            string user = match.Groups[1].Value;
            string list = match.Groups[2].Value;
            return new Parameters(user, list);
        }

        return BaseError.New("Invalid Trakt URL");
    }

    private static Match MatchTraktUrl(string traktUrl)
    {
        Match match = UriTraktRegex().Match(traktUrl);
        if (!match.Success)
        {
            match = UriTraktRegex2().Match(traktUrl);
        }

        return match;
    }

    private async Task<Either<BaseError, ExternalCollection>> DoSync(
        Parameters parameters,
        int syncFrequencyHours,
        bool autoSync,
        CancellationToken cancellationToken)
    {
        string externalId = $"{parameters.User}/{parameters.List}".ToLowerInvariant();

        logger.LogDebug("Querying Trakt collection metadata for {User}/{List}", parameters.User, parameters.List);
        Either<BaseError, TraktCollectionInfo> maybeInfo = await traktApiClient.GetUserList(parameters.User, parameters.List);

        if (maybeInfo.IsLeft)
        {
            BaseError error = maybeInfo.LeftToSeq().Head();
            await mediaCollectionRepository.RecordTraktSyncFailure(externalId, error.Value, cancellationToken);
            return error;
        }

        TraktCollectionInfo info = maybeInfo.RightToSeq().Head();

        logger.LogDebug("Querying Trakt collection items for {User}/{List}", parameters.User, parameters.List);
        Either<BaseError, List<TraktItemWithGuids>> maybeItems = await traktApiClient.GetUserListItems(parameters.User, parameters.List);

        if (maybeItems.IsLeft)
        {
            BaseError error = maybeItems.LeftToSeq().Head();
            await mediaCollectionRepository.RecordTraktSyncFailure(externalId, error.Value, cancellationToken);
            return error;
        }

        List<TraktItemWithGuids> apiItems = maybeItems.RightToSeq().Head();

        // Match items with local media
        var itemsByMediaItemId = new Dictionary<int, int>(); // MediaItemId -> Rank

        foreach (TraktItemWithGuids item in apiItems.OrderBy(i => i.Rank))
        {
            Option<int> maybeMediaItemId = await IdentifyItem(item, cancellationToken);
            foreach (int mediaItemId in maybeMediaItemId)
            {
                itemsByMediaItemId[mediaItemId] = item.Rank;
            }
        }

        string url = $"https://trakt.tv/users/{parameters.User}/lists/{parameters.List}";
        List<(int MediaItemId, int Rank)> items = itemsByMediaItemId.Select(kvp => (kvp.Key, kvp.Value)).ToList();

        return await mediaCollectionRepository.SyncTraktExternalCollection(
            externalId,
            url,
            info.Name,
            info.Description,
            syncFrequencyHours,
            autoSync,
            items,
            cancellationToken);
    }

    private Task<Option<int>> IdentifyItem(
        TraktItemWithGuids item,
        CancellationToken cancellationToken) =>
        item.Kind switch
        {
            TraktItemKind.Movie => mediaCollectionRepository.IdentifyTraktMovie(
                item.Guids,
                item.Title,
                item.Year,
                cancellationToken),
            TraktItemKind.Show => mediaCollectionRepository.IdentifyTraktShow(
                item.Guids,
                item.Title,
                item.Year,
                cancellationToken),
            TraktItemKind.Season => mediaCollectionRepository.IdentifyTraktSeason(
                item.Guids,
                item.Title,
                item.Season,
                cancellationToken),
            TraktItemKind.Episode => mediaCollectionRepository.IdentifyTraktEpisode(
                item.Guids,
                item.Title,
                item.Season,
                item.Episode,
                cancellationToken),
            _ => Task.FromResult(Option<int>.None)
        };

    [GeneratedRegex(@"https:\/\/(?:app\.)?trakt\.tv\/users\/([\w\-_]+)\/(?:lists\/)?([\w\-_]+)")]
    private static partial Regex UriTraktRegex();

    [GeneratedRegex(@"https:\/\/(?:app\.)?trakt\.tv\/lists\/([\w\-_]+)\/([\w\-_]+)")]
    private static partial Regex UriTraktRegex2();

    [GeneratedRegex(@"([\w\-_]+)\/(?:lists\/)?([\w\-_]+)")]
    private static partial Regex ShorthandTraktRegex();

    private sealed record Parameters(string User, string List);
}
