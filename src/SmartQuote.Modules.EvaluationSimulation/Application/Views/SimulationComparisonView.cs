namespace SmartQuote.Modules.EvaluationSimulation.Application.Views;

public sealed record SimulationComparisonView(Guid BaseRunId, Guid TargetRunId, string RequestId,
    int BaseCriteriaVersion, int TargetCriteriaVersion, bool CanAttributeChangesToWeights, bool WeightsChanged,
    string? Warning, IReadOnlyList<SimulationInputDifference> InputDifferences, HistoricalLeader BaseLeader,
    HistoricalLeader TargetLeader, bool LeaderChanged, bool LeadingSupplierChanged,
    IReadOnlyList<CriterionWeightComparison> Criteria, IReadOnlyList<SupplierSimulationComparison> Suppliers);

public sealed record SimulationInputDifference(string Code, string Explanation, string? QuotationId = null,
    string? BaseValue = null, string? TargetValue = null);
public sealed record CriterionWeightComparison(string Key, string Name, decimal? BaseWeight, decimal? TargetWeight);
public sealed record SupplierSimulationComparison(string SupplierKey, string SupplierName, string TaxIdentifier,
    IReadOnlyList<QuotationSimulationComparison> Quotations);
public sealed record QuotationSimulationComparison(string QuotationId, string BaseStatus, string TargetStatus,
    int? BaseRank, int? TargetRank, int? RankChange, decimal? BaseScore, decimal? TargetScore, decimal? ScoreChange,
    IReadOnlyList<CriterionContributionComparison> Contributions, IReadOnlyList<HistoricalExclusion> BaseExclusions,
    IReadOnlyList<HistoricalExclusion> TargetExclusions);
public sealed record CriterionContributionComparison(string Key, string Name, decimal? BaseContribution,
    decimal? TargetContribution, decimal? ContributionChange);
