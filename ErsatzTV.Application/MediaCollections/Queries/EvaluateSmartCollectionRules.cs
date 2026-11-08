namespace ErsatzTV.Application.MediaCollections;

public record EvaluateSmartCollectionRules(List<SmartCollectionRule> Rules) : IRequest<int>;
