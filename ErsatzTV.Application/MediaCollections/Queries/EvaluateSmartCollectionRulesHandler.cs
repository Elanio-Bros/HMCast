namespace ErsatzTV.Application.MediaCollections;

public class EvaluateSmartCollectionRulesHandler(ISmartCollectionRuleEvaluator ruleEvaluator)
    : IRequestHandler<EvaluateSmartCollectionRules, int>
{
    public Task<int> Handle(EvaluateSmartCollectionRules request, CancellationToken cancellationToken) =>
        ruleEvaluator.EvaluateCountAsync(request.Rules, cancellationToken);
}
