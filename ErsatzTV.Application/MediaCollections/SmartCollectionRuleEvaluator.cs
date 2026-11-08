using ErsatzTV.Core.Interfaces.Search;
using ErsatzTV.Core.Search;

namespace ErsatzTV.Application.MediaCollections;

public class SmartCollectionRuleEvaluator(ISearchIndex searchIndex) : ISmartCollectionRuleEvaluator
{
    public async Task<int> EvaluateCountAsync(IReadOnlyList<SmartCollectionRule> rules, CancellationToken cancellationToken = default)
    {
        string query = SmartCollectionQueryBuilder.BuildQuery(rules);
        return await EvaluateQueryCountAsync(query, cancellationToken);
    }

    public async Task<int> EvaluateQueryCountAsync(string query, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return 0;
        }

        try
        {
            SearchResult result = await searchIndex.Search(query.Trim(), string.Empty, 0, 1, cancellationToken);
            return result.TotalCount;
        }
        catch
        {
            return 0;
        }
    }
}
