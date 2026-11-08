namespace ErsatzTV.Application.MediaCollections;

public class CountSmartCollectionItemsHandler(ISmartCollectionRuleEvaluator ruleEvaluator)
    : IRequestHandler<CountSmartCollectionItems, int>
{
    public Task<int> Handle(CountSmartCollectionItems request, CancellationToken cancellationToken) =>
        ruleEvaluator.EvaluateQueryCountAsync(request.Query, cancellationToken);
}
