using System.Text.RegularExpressions;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Trakt;
using ErsatzTV.Core.Trakt;
using ErsatzTV.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ErsatzTV.Application.MediaCollections;

public partial class SyncTraktExternalCollectionHandler(
    ITraktApiClient traktApiClient,
    IDbContextFactory<TvContext> dbContextFactory,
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
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        string externalId = $"{parameters.User}/{parameters.List}".ToLowerInvariant();

        logger.LogDebug("Querying Trakt collection metadata for {User}/{List}", parameters.User, parameters.List);
        Either<BaseError, TraktCollectionInfo> maybeInfo = await traktApiClient.GetUserList(parameters.User, parameters.List);

        if (maybeInfo.IsLeft)
        {
            BaseError error = maybeInfo.LeftToSeq().Head();
            await RecordSyncFailure(dbContext, externalId, error.Value, cancellationToken);
            return error;
        }

        TraktCollectionInfo info = maybeInfo.RightToSeq().Head();

        logger.LogDebug("Querying Trakt collection items for {User}/{List}", parameters.User, parameters.List);
        Either<BaseError, List<TraktItemWithGuids>> maybeItems = await traktApiClient.GetUserListItems(parameters.User, parameters.List);

        if (maybeItems.IsLeft)
        {
            BaseError error = maybeItems.LeftToSeq().Head();
            await RecordSyncFailure(dbContext, externalId, error.Value, cancellationToken);
            return error;
        }

        List<TraktItemWithGuids> apiItems = maybeItems.RightToSeq().Head();

        ExternalCollection externalCollection = await dbContext.ExternalCollections
            .Include(e => e.Collection)
            .ThenInclude(c => c.CollectionItems)
            .FirstOrDefaultAsync(e => e.Provider == ExternalCollectionProvider.Trakt && e.ExternalId == externalId, cancellationToken);

        if (externalCollection is null)
        {
            var collection = new Collection
            {
                Name = info.Name,
                UseCustomPlaybackOrder = true,
                CollectionItems = []
            };

            externalCollection = new ExternalCollection
            {
                Provider = ExternalCollectionProvider.Trakt,
                ExternalId = externalId,
                Collection = collection
            };

            await dbContext.ExternalCollections.AddAsync(externalCollection, cancellationToken);
        }

        if (externalCollection.Collection is null)
        {
            externalCollection.Collection = new Collection
            {
                Name = info.Name,
                UseCustomPlaybackOrder = true,
                CollectionItems = []
            };
        }

        externalCollection.Name = info.Name;
        externalCollection.Description = info.Description;
        externalCollection.Url = $"https://trakt.tv/users/{parameters.User}/lists/{parameters.List}";
        externalCollection.SyncFrequencyHours = syncFrequencyHours;
        externalCollection.AutoSync = autoSync;
        externalCollection.LastSync = DateTimeOffset.UtcNow;
        externalCollection.LastSyncResult = "Success";

        // Match items with local media
        var matchedMediaItemIds = new System.Collections.Generic.HashSet<int>();
        var itemsByMediaItemId = new Dictionary<int, int>(); // MediaItemId -> Rank

        foreach (TraktItemWithGuids item in apiItems.OrderBy(i => i.Rank))
        {
            Option<int> maybeMediaItemId = await IdentifyItem(dbContext, item, cancellationToken);
            foreach (int mediaItemId in maybeMediaItemId)
            {
                matchedMediaItemIds.Add(mediaItemId);
                itemsByMediaItemId[mediaItemId] = item.Rank;
            }
        }

        Collection localCollection = externalCollection.Collection;
        localCollection.CollectionItems ??= [];

        // Remove collection items no longer matched or present in trakt list
        localCollection.CollectionItems.RemoveAll(ci => !matchedMediaItemIds.Contains(ci.MediaItemId));

        // Add or update collection items
        foreach ((int mediaItemId, int rank) in itemsByMediaItemId)
        {
            CollectionItem existingItem = localCollection.CollectionItems.FirstOrDefault(ci => ci.MediaItemId == mediaItemId);
            if (existingItem != null)
            {
                existingItem.OrderIndex = rank;
            }
            else
            {
                localCollection.CollectionItems.Add(new CollectionItem
                {
                    Collection = localCollection,
                    MediaItemId = mediaItemId,
                    OrderIndex = rank
                });
            }
        }

        externalCollection.ItemCount = localCollection.CollectionItems.Count;

        await dbContext.SaveChangesAsync(cancellationToken);

        return externalCollection;
    }

    private static async Task RecordSyncFailure(
        TvContext dbContext,
        string externalId,
        string error,
        CancellationToken cancellationToken)
    {
        ExternalCollection existing = await dbContext.ExternalCollections
            .FirstOrDefaultAsync(e => e.Provider == ExternalCollectionProvider.Trakt && e.ExternalId == externalId, cancellationToken);

        if (existing != null)
        {
            existing.LastSync = DateTimeOffset.UtcNow;
            existing.LastSyncResult = error;
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    private static async Task<Option<int>> IdentifyItem(
        TvContext dbContext,
        TraktItemWithGuids item,
        CancellationToken cancellationToken) =>
        item.Kind switch
        {
            TraktItemKind.Movie => await IdentifyMovie(dbContext, item, cancellationToken),
            TraktItemKind.Show => await IdentifyShow(dbContext, item, cancellationToken),
            TraktItemKind.Season => await IdentifySeason(dbContext, item, cancellationToken),
            TraktItemKind.Episode => await IdentifyEpisode(dbContext, item, cancellationToken),
            _ => Option<int>.None
        };

    private static async Task<Option<int>> IdentifyMovie(
        TvContext dbContext,
        TraktItemWithGuids item,
        CancellationToken cancellationToken)
    {
        List<string> guids = item.Guids;

        Option<int> maybeMovieByGuid = await dbContext.MovieMetadata
            .AsNoTracking()
            .Filter(mm => mm.Guids.Any(g => guids.Contains(g.Guid)))
            .FirstOrDefaultAsync(cancellationToken)
            .Map(Optional)
            .MapT(mm => mm.MovieId);

        foreach (int movieId in maybeMovieByGuid)
        {
            return movieId;
        }

        Option<int> maybeMovieByTitleYear = await dbContext.MovieMetadata
            .AsNoTracking()
            .Filter(mm => mm.Title == item.Title && mm.Year == item.Year)
            .FirstOrDefaultAsync(cancellationToken)
            .Map(Optional)
            .MapT(mm => mm.MovieId);

        foreach (int movieId in maybeMovieByTitleYear)
        {
            return movieId;
        }

        return Option<int>.None;
    }

    private static async Task<Option<int>> IdentifyShow(
        TvContext dbContext,
        TraktItemWithGuids item,
        CancellationToken cancellationToken)
    {
        List<string> guids = item.Guids;

        Option<int> maybeShowByGuid = await dbContext.ShowMetadata
            .AsNoTracking()
            .Filter(sm => sm.Guids.Any(g => guids.Contains(g.Guid)))
            .FirstOrDefaultAsync(cancellationToken)
            .Map(Optional)
            .MapT(sm => sm.ShowId);

        foreach (int showId in maybeShowByGuid)
        {
            return showId;
        }

        Option<int> maybeShowByTitleYear = await dbContext.ShowMetadata
            .AsNoTracking()
            .Filter(sm => sm.Title == item.Title && sm.Year == item.Year)
            .FirstOrDefaultAsync(cancellationToken)
            .Map(Optional)
            .MapT(sm => sm.ShowId);

        foreach (int showId in maybeShowByTitleYear)
        {
            return showId;
        }

        return Option<int>.None;
    }

    private static async Task<Option<int>> IdentifySeason(
        TvContext dbContext,
        TraktItemWithGuids item,
        CancellationToken cancellationToken)
    {
        List<string> guids = item.Guids;

        Option<int> maybeSeasonByGuid = await dbContext.SeasonMetadata
            .AsNoTracking()
            .Filter(sm => sm.Guids.Any(g => guids.Contains(g.Guid)))
            .FirstOrDefaultAsync(cancellationToken)
            .Map(Optional)
            .MapT(sm => sm.SeasonId);

        foreach (int seasonId in maybeSeasonByGuid)
        {
            return seasonId;
        }

        Option<int> maybeSeasonByTitleYear = await dbContext.Seasons
            .AsNoTracking()
            .Filter(s => s.SeasonNumber == item.Season && s.Show.ShowMetadata.Any(sm => sm.Title == item.Title))
            .FirstOrDefaultAsync(cancellationToken)
            .Map(Optional)
            .MapT(s => s.Id);

        foreach (int seasonId in maybeSeasonByTitleYear)
        {
            return seasonId;
        }

        return Option<int>.None;
    }

    private static async Task<Option<int>> IdentifyEpisode(
        TvContext dbContext,
        TraktItemWithGuids item,
        CancellationToken cancellationToken)
    {
        List<string> guids = item.Guids;

        Option<int> maybeEpisodeByGuid = await dbContext.EpisodeMetadata
            .AsNoTracking()
            .Filter(em => em.Guids.Any(g => guids.Contains(g.Guid)))
            .FirstOrDefaultAsync(cancellationToken)
            .Map(Optional)
            .MapT(em => em.EpisodeId);

        foreach (int episodeId in maybeEpisodeByGuid)
        {
            return episodeId;
        }

        Option<int> maybeEpisodeByTitleYear = await dbContext.EpisodeMetadata
            .AsNoTracking()
            .Filter(em => em.EpisodeNumber == item.Episode && em.Episode.Season.SeasonNumber == item.Season && em.Episode.Season.Show.ShowMetadata.Any(sm => sm.Title == item.Title))
            .FirstOrDefaultAsync(cancellationToken)
            .Map(Optional)
            .MapT(em => em.EpisodeId);

        foreach (int episodeId in maybeEpisodeByTitleYear)
        {
            return episodeId;
        }

        return Option<int>.None;
    }

    [GeneratedRegex(@"https:\/\/(?:app\.)?trakt\.tv\/users\/([\w\-_]+)\/(?:lists\/)?([\w\-_]+)")]
    private static partial Regex UriTraktRegex();

    [GeneratedRegex(@"https:\/\/(?:app\.)?trakt\.tv\/lists\/([\w\-_]+)\/([\w\-_]+)")]
    private static partial Regex UriTraktRegex2();

    [GeneratedRegex(@"([\w\-_]+)\/(?:lists\/)?([\w\-_]+)")]
    private static partial Regex ShorthandTraktRegex();

    private sealed record Parameters(string User, string List);
}
