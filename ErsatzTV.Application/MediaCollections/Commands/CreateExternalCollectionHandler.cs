using System.Text.RegularExpressions;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Search;
using ErsatzTV.Infrastructure.Data;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ErsatzTV.Application.MediaCollections;

public partial class CreateExternalCollectionHandler(
    IDbContextFactory<TvContext> dbContextFactory,
    ISearchTargets searchTargets)
    : IRequestHandler<CreateExternalCollection, Either<BaseError, ExternalCollectionViewModel>>
{
    public async Task<Either<BaseError, ExternalCollectionViewModel>> Handle(
        CreateExternalCollection request,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        Validation<BaseError, ExternalCollectionData> validation = await Validate(dbContext, request, cancellationToken);
        return await validation.Match(
            data => PersistExternalCollection(dbContext, data, cancellationToken),
            error => Task.FromResult<Either<BaseError, ExternalCollectionViewModel>>(error.Join()));
    }

    private static async Task<Validation<BaseError, ExternalCollectionData>> Validate(
        TvContext dbContext,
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

        bool duplicateName = await dbContext.Collections
            .AnyAsync(c => c.Name == trimmedName, cancellationToken) ||
            await dbContext.ExternalCollections
            .AnyAsync(e => e.Name == trimmedName, cancellationToken);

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

                bool duplicateExternalId = await dbContext.ExternalCollections
                    .AnyAsync(e => e.Provider == ExternalCollectionProvider.Trakt && e.ExternalId == externalId, cancellationToken);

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
        TvContext dbContext,
        ExternalCollectionData data,
        CancellationToken cancellationToken)
    {
        var collection = new Collection
        {
            Name = data.Name,
            UseCustomPlaybackOrder = true,
            CollectionItems = []
        };

        await dbContext.Collections.AddAsync(collection, cancellationToken);

        var externalCollection = new ExternalCollection
        {
            Name = data.Name,
            Description = data.Description,
            Provider = data.Provider,
            ExternalId = data.ExternalId,
            Url = data.Url,
            AutoSync = data.AutoSync,
            SyncFrequencyHours = data.SyncFrequencyHours,
            ItemCount = 0,
            LastSync = null,
            LastSyncResult = null,
            Collection = collection
        };

        await dbContext.ExternalCollections.AddAsync(externalCollection, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);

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
