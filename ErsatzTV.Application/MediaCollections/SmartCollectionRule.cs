namespace ErsatzTV.Application.MediaCollections;

public class SmartCollectionRule
{
    public SmartCollectionRuleField Field { get; set; } = SmartCollectionRuleField.Genre;
    public SmartCollectionRuleOperator Operator { get; set; } = SmartCollectionRuleOperator.Equals;
    public string Value { get; set; } = string.Empty;
    public SmartCollectionBooleanConnector Connector { get; set; } = SmartCollectionBooleanConnector.And;

    public SmartCollectionRule()
    {
    }

    public SmartCollectionRule(
        SmartCollectionRuleField field,
        string value,
        SmartCollectionRuleOperator op = SmartCollectionRuleOperator.Equals,
        SmartCollectionBooleanConnector connector = SmartCollectionBooleanConnector.And)
    {
        Field = field;
        Value = value;
        Operator = op;
        Connector = connector;
    }
}
