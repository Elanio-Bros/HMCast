using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Trakt;
using ErsatzTV.Core.Trakt;
using ErsatzTV.Infrastructure.Trakt.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ErsatzTV.Infrastructure.Trakt;

public class TraktApiClient(
    ITraktApi traktApi,
    IOptions<TraktConfiguration> traktConfiguration,
    ILogger<TraktApiClient> logger)
    : ITraktApiClient
{
    public async Task<Either<BaseError, TraktCollectionInfo>> GetUserList(string user, string list)
    {
        try
        {
            TraktApiListResponse response = string.Equals(user, "official", StringComparison.OrdinalIgnoreCase)
                ? await traktApi.GetOfficialList(traktConfiguration.Value.ClientId, list)
                : await traktApi.GetUserList(traktConfiguration.Value.ClientId, user, list);

            return new TraktCollectionInfo(
                response.User?.Ids?.Slug ?? user,
                response.Ids?.Slug ?? list,
                response.Name,
                response.Description,
                response.ItemCount,
                response.Ids?.Trakt ?? 0);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error getting trakt collection");
            return BaseError.New(ex.Message);
        }
    }

    public async Task<Either<BaseError, List<TraktItemWithGuids>>> GetUserListItems(string user, string list)
    {
        try
        {
            var result = new List<TraktItemWithGuids>();

            List<TraktApiItemResponse> apiItems = string.Equals(user, "official", StringComparison.OrdinalIgnoreCase)
                ? await traktApi.GetOfficialListItems(traktConfiguration.Value.ClientId, list)
                : await traktApi.GetUserListItems(traktConfiguration.Value.ClientId, user, list);

            foreach (TraktApiItemResponse apiItem in apiItems)
            {
                TraktItemWithGuids item = apiItem.Type.ToLowerInvariant() switch
                {
                    "movie" => new TraktItemWithGuids(
                        apiItem.Id,
                        apiItem.Rank,
                        $"{apiItem.Movie.Title} ({apiItem.Movie.Year})",
                        apiItem.Movie.Title,
                        apiItem.Movie.Year,
                        0,
                        0,
                        TraktItemKind.Movie,
                        GuidsFromIds(apiItem.Movie.Ids)),
                    "show" => new TraktItemWithGuids(
                        apiItem.Id,
                        apiItem.Rank,
                        $"{apiItem.Show.Title} ({apiItem.Show.Year})",
                        apiItem.Show.Title,
                        apiItem.Show.Year,
                        0,
                        0,
                        TraktItemKind.Show,
                        GuidsFromIds(apiItem.Show.Ids)),
                    "season" => new TraktItemWithGuids(
                        apiItem.Id,
                        apiItem.Rank,
                        $"{apiItem.Show.Title} ({apiItem.Show.Year}) S{apiItem.Season.Number:00}",
                        apiItem.Show.Title,
                        apiItem.Show.Year,
                        apiItem.Season.Number,
                        0,
                        TraktItemKind.Season,
                        GuidsFromIds(apiItem.Season.Ids)),
                    "episode" => new TraktItemWithGuids(
                        apiItem.Id,
                        apiItem.Rank,
                        $"{apiItem.Show.Title} ({apiItem.Show.Year}) S{apiItem.Episode.Season:00}E{apiItem.Episode.Number:00}",
                        apiItem.Show.Title,
                        apiItem.Show.Year,
                        apiItem.Episode.Season,
                        apiItem.Episode.Number,
                        TraktItemKind.Episode,
                        GuidsFromIds(apiItem.Episode.Ids)),
                    _ => null
                };

                if (item != null)
                {
                    result.Add(item);
                }
            }

            return result;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error getting trakt collection items");
            return BaseError.New(ex.Message);
        }
    }

    private static List<string> GuidsFromIds(TraktApiItemIds ids)
    {
        var result = new List<string>();

        if (!string.IsNullOrWhiteSpace(ids.Imdb))
        {
            result.Add($"imdb://{ids.Imdb}");
        }

        if (ids.Tmdb.HasValue)
        {
            result.Add($"tmdb://{ids.Tmdb.Value}");
        }

        if (ids.Tvdb.HasValue)
        {
            result.Add($"tvdb://{ids.Tvdb.Value}");
        }

        return result;
    }
}
