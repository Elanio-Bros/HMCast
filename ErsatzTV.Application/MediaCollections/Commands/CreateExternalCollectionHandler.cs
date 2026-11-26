using System.Text.RegularExpressions;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Search;
using MediatR;

namespace ErsatzTV.Application.MediaCollections;

public partial class CreateExternalCollectionHandler(
    IMediaCollectionRepository mediaCollectionRepository,
    ISearchTargets searchTargets)
    : IRequestHandler<CreateExternalCollection, Either<BaseError, ExternalCollectionViewModel>>
{
    public async Task<Either<BaseError, ExternalCollectionViewModel>> Handle(
        CreateExternalCollection request,
        CancellationToken cancellationToken)
    {
        Validation<BaseError, ExternalCollectionData> validation = await Validate(request, cancellationToken);
        return await validation.Match(
            data => PersistExternalCollection(data, cancellationToken),
            error => Task.FromResult<Either<BaseError, ExternalCollectionViewModel>>(error.Join()));
    }

    private async Task<Validation<BaseError, ExternalCollectionData>> Validate(
        CreateExternalCollection request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return BaseError.New("Collection name must not be empty.");
        }

        string trimmedName = request.Name.Trim();
        if (trimmedName.Length > 50)
        {
            return BaseError.New("Collection name must not exceed 50 characters.");
        }

        bool duplicateName = await mediaCollectionRepository.CollectionOrExternalNameExists(
            trimmedName,
            cancellationToken);

        if (duplicateName)
        {
            return BaseError.New("A collection with this name already exists.");
        }

        int frequencyHours = request.SyncFrequencyHours > 0 ? request.SyncFrequencyHours : 24;

        string externalId;
        string url;

        switch (request.Provider)
        {
            case ExternalCollectionProvider.Trakt:
            {
                string raw = !string.IsNullOrWhiteSpace(request.Url) ? request.Url.Trim() : request.ExternalId?.Trim();
                if (string.IsNullOrWhiteSpace(raw))
                {
                    return BaseError.New("Trakt URL or list slug must be provided.");
                }

                Match match = Uri.IsWellFormedUriString(raw, UriKind.Absolute)
                    ? MatchTraktUrl(raw)
                    : ShorthandTraktRegex().Match(raw);

                if (!match.Success)
                {
                    return BaseError.New("Invalid Trakt URL or list slug. Expected format: https://trakt.tv/users/{user}/lists/{list} or {user}/{list}");
                }

                string user = match.Groups[1].Value;
                string list = match.Groups[2].Value;
                externalId = $"{user}/{list}".ToLowerInvariant();
                url = $"https://trakt.tv/users/{user}/lists/{list}";

                bool duplicateExternalId = await mediaCollectionRepository.TraktExternalCollectionExists(
                    externalId,
                    cancellationToken);

                if (duplicateExternalId)
                {
                    return BaseError.New("An external collection with this Trakt list already exists.");
                }

                break;
            }
            default:
            {
                if (string.IsNullOrWhiteSpace(request.Url) && string.IsNullOrWhiteSpace(request.ExternalId))
                {
                    return BaseError.New("URL or External ID must be provided.");
                }

                externalId = request.ExternalId?.Trim() ?? request.Url?.Trim();
                url = request.Url?.Trim() ?? request.ExternalId?.Trim();
                break;
            }
        }

        return new ExternalCollectionData(
            trimmedName,
            request.Description?.Trim(),
            request.Provider,
            externalId,
            url,
            request.AutoSync,
            frequencyHours);
    }

    private async Task<Either<BaseError, ExternalCollectionViewModel>> PersistExternalCollection(
        ExternalCollectionData data,
        CancellationToken cancellationToken)
    {
        ExternalCollection externalCollection = await mediaCollectionRepository.CreateExternalCollection(
            data.Name,
            data.Description,
            data.Provider,
            data.ExternalId,
            data.Url,
            data.AutoSync,
            data.SyncFrequencyHours,
            cancellationToken);

        searchTargets.SearchTargetsChanged();

        return new ExternalCollectionViewModel(
            externalCollection.Id,
            externalCollection.Name,
            externalCollection.Description,
            externalCollection.Provider,
            externalCollection.ExternalId,
            externalCollection.Url,
            externalCollection.AutoSync,
            externalCollection.SyncFrequencyHours,
            externalCollection.LastSync,
            externalCollection.LastSyncResult,
            externalCollection.ItemCount,
            externalCollection.CollectionId);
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

    [GeneratedRegex(@"https:\/\/(?:app\.)?trakt\.tv\/users\/([\w\-_]+)\/(?:lists\/)?([\w\-_]+)")]
    private static partial Regex UriTraktRegex();

    [GeneratedRegex(@"https:\/\/(?:app\.)?trakt\.tv\/lists\/([\w\-_]+)\/([\w\-_]+)")]
    private static partial Regex UriTraktRegex2();

    [GeneratedRegex(@"^([\w\-_]+)\/(?:lists\/)?([\w\-_]+)$")]
    private static partial Regex ShorthandTraktRegex();

    private sealed record ExternalCollectionData(
        string Name,
        string Description,
        ExternalCollectionProvider Provider,
        string ExternalId,
        string Url,
        bool AutoSync,
        int SyncFrequencyHours);
}
