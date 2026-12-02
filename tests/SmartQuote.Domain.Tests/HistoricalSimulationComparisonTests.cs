using SmartQuote.Modules.EvaluationSimulation.Application;
using SmartQuote.Modules.EvaluationSimulation.Application.Views;
using Xunit;

namespace SmartQuote.Domain.Tests;

[Trait("Category", "Unit")]
public sealed class HistoricalSimulationComparisonTests
{
    private static readonly DateOnly RateDate = new(2026, 11, 30);
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    [Fact, Trait("Story", "US-TB03"), Trait("Scenario", "E2")]
    public void AChangedRateOrChangedRulePreventsAttributingDifferencesOnlyToWeights()
    {
        var origin = Run();
        var rule = origin.Criteria[0] with { Id = Guid.NewGuid(), Weight = 45, ExpectedValue = "500" };
        var target = origin with { RunId = Guid.NewGuid(), Criteria = [rule], ExchangeRate = origin.ExchangeRate! with { Rate = 3.7m } };
        var comparison = HistoricalSimulationComparison.Compare(origin, target);
        Assert.True(comparison.WeightsChanged);
        Assert.False(comparison.CanAttributeChangesToWeights);
        Assert.Contains(comparison.InputDifferences, d => d.Code == "EXCHANGE_RATE_CHANGED");
        Assert.Contains(comparison.InputDifferences, d => d.Code == "CRITERION_RULE_CHANGED");
    }

    [Fact, Trait("Story", "US-TB03"), Trait("Scenario", "E1")]
    public void AnAbsentQuotationAndStoredTiedLeadersAreExplicitInTheComparison()
    {
        var origin = Run();
        var other = origin.Quotations[0] with { QuotationId = "other", Rank = 2 };
        origin = origin with
        {
            Quotations = [origin.Quotations[0], other],
            Leader = origin.Leader with { QuotationsWithSameStoredScore = ["quote", "other"] }
        };
        var target = origin with { RunId = Guid.NewGuid(), Quotations = [origin.Quotations[0]],
            Leader = origin.Leader with { QuotationsWithSameStoredScore = ["quote"] } };
        var comparison = HistoricalSimulationComparison.Compare(origin, target);
        Assert.Equal(new[] { "quote", "other" }, comparison.BaseLeader.QuotationsWithSameStoredScore);
        var absent = comparison.Suppliers[0].Quotations.Single(q => q.QuotationId == "other");
        Assert.Equal("Absent", absent.TargetStatus);
        Assert.Null(absent.RankChange);
        Assert.Null(absent.ScoreChange);
        Assert.Contains(comparison.InputDifferences, difference => difference.Code == "QUOTATION_REMOVED");
    }

    private static HistoricalSimulationView Run()
    {
        var criterion = new HistoricalCriterion(Guid.NewGuid(), "Price:Weighted:totalprice",
            "Precio", "Price", "Weighted", "totalPrice", "LessThanOrEqual", "999999", "PEN", 60);
        var quote = new HistoricalQuote("quote", 1, "supplier", "Supplier", "20123456789", "Enabled", 1, RateDate,
            false, "USD", 100, 350, 3, "Ranked", 1, 1, [new(criterion.Id, criterion.Key, true, 1, 0.6m, "Price contribution")], [], []);
        return new(Guid.NewGuid(), Guid.NewGuid(), 1, "request", 0, "SingleSupplier", "fingerprint", Now, RateDate,
            "request-signature", true, [criterion], [quote], new("USD", "PEN", 3.5m, "V", RateDate, "SUNAT", Now),
            new("quote", "supplier", 1, ["quote"]), null);
    }
}
