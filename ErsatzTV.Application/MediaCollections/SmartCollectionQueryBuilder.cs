using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ErsatzTV.Application.MediaCollections;

public static partial class SmartCollectionQueryBuilder
{
    public static string BuildQuery(IReadOnlyList<SmartCollectionRule> rules)
    {
        if (rules == null || rules.Count == 0)
        {
            return string.Empty;
        }

        var validRules = rules.Where(r => !string.IsNullOrWhiteSpace(r.Value)).ToList();
        if (validRules.Count == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();

        for (var i = 0; i < validRules.Count; i++)
        {
            SmartCollectionRule rule = validRules[i];
            string clause = FormatRuleClause(rule);

            if (string.IsNullOrWhiteSpace(clause))
            {
                continue;
            }

            if (sb.Length > 0)
            {
                SmartCollectionBooleanConnector connector = validRules[i - 1].Connector;
                sb.Append(connector == SmartCollectionBooleanConnector.Or ? " OR " : " AND ");
            }

            sb.Append(clause);
        }

        return sb.ToString();
    }

    private static string FormatRuleClause(SmartCollectionRule rule)
    {
        string rawValue = rule.Value?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return string.Empty;
        }

        switch (rule.Field)
        {
            case SmartCollectionRuleField.Genre:
                return FormatTextClause("genre", rawValue, rule.Operator);

            case SmartCollectionRuleField.Tag:
                return FormatTextClause("tag", rawValue, rule.Operator);

            case SmartCollectionRuleField.Studio:
                return FormatTextClause("studio", rawValue, rule.Operator);

            case SmartCollectionRuleField.Actor:
                return FormatTextClause("actor", rawValue, rule.Operator);

            case SmartCollectionRuleField.Year:
                return FormatYearClause(rawValue, rule.Operator);

            case SmartCollectionRuleField.Resolution:
                return FormatResolutionClause(rawValue, rule.Operator);

            default:
                return string.Empty;
        }
    }

    private static string FormatTextClause(string field, string value, SmartCollectionRuleOperator op)
    {
        string cleanValue = CleanQuotes(value);
        string term = $"{field}:\"{cleanValue}\"";

        return op switch
        {
            SmartCollectionRuleOperator.NotEquals => $"NOT {term}",
            _ => term
        };
    }

    private static string FormatYearClause(string value, SmartCollectionRuleOperator op)
    {
        string clean = CleanQuotes(value);
        if (int.TryParse(clean, NumberStyles.Integer, CultureInfo.InvariantCulture, out int year))
        {
            return op switch
            {
                SmartCollectionRuleOperator.NotEquals => $"NOT year:{year}",
                SmartCollectionRuleOperator.GreaterThan => $"year:[{year + 1} TO *]",
                SmartCollectionRuleOperator.LessThan => $"year:[* TO {year - 1}]",
                _ => $"year:{year}"
            };
        }

        return op == SmartCollectionRuleOperator.NotEquals ? $"NOT year:{clean}" : $"year:{clean}";
    }

    private static string FormatResolutionClause(string value, SmartCollectionRuleOperator op)
    {
        string clean = CleanQuotes(value).Trim();
        string normalized = NormalizeResolution(clean);

        if (int.TryParse(normalized, NumberStyles.Integer, CultureInfo.InvariantCulture, out int height))
        {
            return op switch
            {
                SmartCollectionRuleOperator.NotEquals => $"NOT height:{height}",
                SmartCollectionRuleOperator.GreaterThan => $"height:[{height + 1} TO *]",
                SmartCollectionRuleOperator.LessThan => $"height:[* TO {height - 1}]",
                _ => $"height:{height}"
            };
        }

        return op == SmartCollectionRuleOperator.NotEquals ? $"NOT height:{normalized}" : $"height:{normalized}";
    }

    public static string NormalizeResolution(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return "1080";
        }

        string trimmed = input.Trim();
        if (trimmed.Equals("4k", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("2160p", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("uhd", StringComparison.OrdinalIgnoreCase))
        {
            return "2160";
        }

        if (trimmed.EndsWith("p", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith("i", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^1];
        }

        return trimmed;
    }

    private static string CleanQuotes(string val)
    {
        if (string.IsNullOrWhiteSpace(val))
        {
            return string.Empty;
        }

        return val.Trim().Trim('"', '\'');
    }

    public static bool TryParse(string query, out List<SmartCollectionRule> rules)
    {
        rules = [];
        if (string.IsNullOrWhiteSpace(query))
        {
            return false;
        }

        try
        {
            // Expressão regular para capturar cláusulas do tipo: [NOT ]field:(value|[range])
            // separadas por AND ou OR
            var pattern = @"(?:\b(AND|OR)\b\s+)?(NOT\s+)?([a-zA-Z_]+):(?:\(""([^""]+)""\)|""([^""]+)""|\[([0-9*]+)\s+TO\s+([0-9*]+)\]|([^\s\(\)]+))";
            MatchCollection matches = Regex.Matches(query.Trim(), pattern, RegexOptions.IgnoreCase);

            if (matches.Count == 0)
            {
                return false;
            }

            for (var i = 0; i < matches.Count; i++)
            {
                Match match = matches[i];
                string connectorStr = match.Groups[1].Value;
                bool isNot = !string.IsNullOrWhiteSpace(match.Groups[2].Value);
                string fieldStr = match.Groups[3].Value.ToLowerInvariant();
                string quotedValue = match.Groups[4].Success ? match.Groups[4].Value : match.Groups[5].Value;
                string rangeStart = match.Groups[6].Value;
                string rangeEnd = match.Groups[7].Value;
                string bareValue = match.Groups[8].Value;

                SmartCollectionRuleField field;
                switch (fieldStr)
                {
                    case "genre":
                        field = SmartCollectionRuleField.Genre;
                        break;
                    case "year":
                    case "release_date":
                        field = SmartCollectionRuleField.Year;
                        break;
                    case "tag":
                        field = SmartCollectionRuleField.Tag;
                        break;
                    case "studio":
                        field = SmartCollectionRuleField.Studio;
                        break;
                    case "actor":
                        field = SmartCollectionRuleField.Actor;
                        break;
                    case "height":
                    case "resolution":
                        field = SmartCollectionRuleField.Resolution;
                        break;
                    default:
                        continue;
                }

                SmartCollectionRuleOperator op = isNot
                    ? SmartCollectionRuleOperator.NotEquals
                    : SmartCollectionRuleOperator.Equals;

                string val = !string.IsNullOrEmpty(quotedValue) ? quotedValue : bareValue;

                if (!string.IsNullOrEmpty(rangeStart) || !string.IsNullOrEmpty(rangeEnd))
                {
                    if (rangeStart == "*" && int.TryParse(rangeEnd, out int max))
                    {
                        op = SmartCollectionRuleOperator.LessThan;
                        val = (max + 1).ToString(CultureInfo.InvariantCulture);
                    }
                    else if (rangeEnd == "*" && int.TryParse(rangeStart, out int min))
                    {
                        op = SmartCollectionRuleOperator.GreaterThan;
                        val = (min - 1).ToString(CultureInfo.InvariantCulture);
                    }
                }

                if (string.IsNullOrWhiteSpace(val))
                {
                    continue;
                }

                var rule = new SmartCollectionRule(field, val, op);

                if (rules.Count > 0 && connectorStr.Equals("OR", StringComparison.OrdinalIgnoreCase))
                {
                    rules[^1].Connector = SmartCollectionBooleanConnector.Or;
                }

                rules.Add(rule);
            }

            return rules.Count > 0;
        }
        catch
        {
            rules = [];
            return false;
        }
    }
}
