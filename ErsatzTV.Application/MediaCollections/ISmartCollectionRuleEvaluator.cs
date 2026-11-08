namespace ErsatzTV.Application.MediaCollections;

public interface ISmartCollectionRuleEvaluator
{
    Task<int> EvaluateCountAsync(IReadOnlyList<SmartCollectionRule> rules, CancellationToken cancellationToken = default);
    Task<int> EvaluateQueryCountAsync(string query, CancellationToken cancellationToken = default);
}
