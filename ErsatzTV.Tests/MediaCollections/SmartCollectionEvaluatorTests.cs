using ErsatzTV.Application.MediaCollections;
using ErsatzTV.Core.Interfaces.Search;
using ErsatzTV.Core.Search;
using NSubstitute;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Tests.MediaCollections;

[TestFixture]
public class SmartCollectionEvaluatorTests
{
    [Test]
    public void BuildQuery_WithTwoRules_AndConnector_ShouldGenerateExpectedQuery()
    {
        var rules = new List<SmartCollectionRule>
        {
            new(SmartCollectionRuleField.Genre, "Action", SmartCollectionRuleOperator.Equals, SmartCollectionBooleanConnector.And),
            new(SmartCollectionRuleField.Year, "2022", SmartCollectionRuleOperator.Equals, SmartCollectionBooleanConnector.And)
        };

        string query = SmartCollectionQueryBuilder.BuildQuery(rules);

        query.ShouldBe("genre:\"Action\" AND year:2022");
    }

    [Test]
    public void BuildQuery_WithAlternativeRules_OrConnector_ShouldGenerateExpectedQuery()
    {
        var rules = new List<SmartCollectionRule>
        {
            new(SmartCollectionRuleField.Studio, "Universal Pictures", SmartCollectionRuleOperator.Equals, SmartCollectionBooleanConnector.Or),
            new(SmartCollectionRuleField.Resolution, "1080p", SmartCollectionRuleOperator.Equals, SmartCollectionBooleanConnector.And)
        };

        string query = SmartCollectionQueryBuilder.BuildQuery(rules);

        query.ShouldBe("studio:\"Universal Pictures\" OR height:1080");
    }

    [Test]
    public void BuildQuery_WithTagsAndActors_ShouldGenerateExpectedQuery()
    {
        var rules = new List<SmartCollectionRule>
        {
            new(SmartCollectionRuleField.Actor, "Tom Cruise", SmartCollectionRuleOperator.Equals, SmartCollectionBooleanConnector.And),
            new(SmartCollectionRuleField.Tag, "Sci-Fi", SmartCollectionRuleOperator.NotEquals, SmartCollectionBooleanConnector.And)
        };

        string query = SmartCollectionQueryBuilder.BuildQuery(rules);

        query.ShouldBe("actor:\"Tom Cruise\" AND NOT tag:\"Sci-Fi\"");
    }

    [Test]
    public void BuildQuery_WithRangeOperators_ShouldGenerateRangeQueries()
    {
        var rules = new List<SmartCollectionRule>
        {
            new(SmartCollectionRuleField.Year, "2010", SmartCollectionRuleOperator.GreaterThan, SmartCollectionBooleanConnector.And),
            new(SmartCollectionRuleField.Resolution, "720p", SmartCollectionRuleOperator.LessThan, SmartCollectionBooleanConnector.And)
        };

        string query = SmartCollectionQueryBuilder.BuildQuery(rules);

        query.ShouldBe("year:[2011 TO *] AND height:[* TO 719]");
    }

    [Test]
    public async Task Evaluator_WithTwoRules_CountChangesWhenRuleEdited()
    {
        ISearchIndex searchIndex = Substitute.For<ISearchIndex>();

        searchIndex.Search("genre:\"Action\" AND year:2022", Arg.Any<string>(), 0, 1, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SearchResult([], 14)));

        searchIndex.Search("genre:\"Action\" AND year:1999", Arg.Any<string>(), 0, 1, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SearchResult([], 3)));

        var evaluator = new SmartCollectionRuleEvaluator(searchIndex);

        var rules = new List<SmartCollectionRule>
        {
            new(SmartCollectionRuleField.Genre, "Action", SmartCollectionRuleOperator.Equals, SmartCollectionBooleanConnector.And),
            new(SmartCollectionRuleField.Year, "2022", SmartCollectionRuleOperator.Equals, SmartCollectionBooleanConnector.And)
        };

        // 1. Contagem inicial com Ano = 2022
        int countBefore = await evaluator.EvaluateCountAsync(rules);
        countBefore.ShouldBe(14);

        // 2. Edita a regra para Ano = 1999
        rules[1].Value = "1999";

        // 3. Contagem após edição muda para 3
        int countAfter = await evaluator.EvaluateCountAsync(rules);
        countAfter.ShouldBe(3);

        countAfter.ShouldNotBe(countBefore);
    }

    [Test]
    public async Task CountSmartCollectionItems_QueryHandler_ShouldReturnCount()
    {
        ISmartCollectionRuleEvaluator evaluator = Substitute.For<ISmartCollectionRuleEvaluator>();
        evaluator.EvaluateQueryCountAsync("genre:\"Action\" AND year:2022", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(14));

        var handler = new CountSmartCollectionItemsHandler(evaluator);
        int result = await handler.Handle(new CountSmartCollectionItems("genre:\"Action\" AND year:2022"), CancellationToken.None);

        result.ShouldBe(14);
    }

    [Test]
    public async Task EvaluateSmartCollectionRules_QueryHandler_ShouldReturnCount()
    {
        ISmartCollectionRuleEvaluator evaluator = Substitute.For<ISmartCollectionRuleEvaluator>();
        var rules = new List<SmartCollectionRule>
        {
            new(SmartCollectionRuleField.Studio, "Warner Bros", SmartCollectionRuleOperator.Equals, SmartCollectionBooleanConnector.And)
        };

        evaluator.EvaluateCountAsync(rules, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(8));

        var handler = new EvaluateSmartCollectionRulesHandler(evaluator);
        int result = await handler.Handle(new EvaluateSmartCollectionRules(rules), CancellationToken.None);

        result.ShouldBe(8);
    }

    [Test]
    public void TryParse_ShouldExtractRules_FromQueryString()
    {
        const string query = "genre:\"Action\" AND year:2022";

        bool success = SmartCollectionQueryBuilder.TryParse(query, out List<SmartCollectionRule> rules);

        success.ShouldBeTrue();
        rules.Count.ShouldBe(2);

        rules[0].Field.ShouldBe(SmartCollectionRuleField.Genre);
        rules[0].Value.ShouldBe("Action");
        rules[0].Connector.ShouldBe(SmartCollectionBooleanConnector.And);

        rules[1].Field.ShouldBe(SmartCollectionRuleField.Year);
        rules[1].Value.ShouldBe("2022");
    }
}
