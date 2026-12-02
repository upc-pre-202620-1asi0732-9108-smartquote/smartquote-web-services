namespace SmartQuote.Modules.EvaluationSimulation.Application.Views;

public sealed record HistoricalSimulationView(Guid RunId, Guid ScenarioId, int CriteriaVersion, string RequestId,
    long TechnicalRevision, string Mode, string InputFingerprint, DateTimeOffset ExecutedAt, DateOnly? OperationDate,
    string RequestSignature, bool HasCriteriaDefinition, IReadOnlyList<HistoricalCriterion> Criteria,
    IReadOnlyList<HistoricalQuote> Quotations, HistoricalExchangeRate? ExchangeRate,
    HistoricalLeader Leader, HistoricalDistribution? Distribution);

public sealed record HistoricalCriterion(Guid Id, string Key, string Name, string Category, string Mode,
    string TargetField, string Operator, string ExpectedValue, string Unit, decimal Weight);

public sealed record HistoricalQuote(string QuotationId, long Version, string SupplierKey, string SupplierName,
    string SupplierTaxIdentifier, string? SupplierEligibility, long SupplierEligibilityVersion,
    DateOnly? ValidUntil, bool? IsExpired, string OriginalCurrency, decimal OriginalTotal,
    decimal? ComparableTotalPen, int DeliveryLeadTimeDays, string Status, int? Rank, decimal? Score,
    IReadOnlyList<HistoricalCriterionResult> Criteria, IReadOnlyList<HistoricalExclusion> Exclusions,
    IReadOnlyList<HistoricalQuoteLine> Lines);

public sealed record HistoricalQuoteLine(string? LineId, string? ItemId, int Number, string Description,
    decimal Quantity, string Unit, decimal UnitPrice);
public sealed record HistoricalCriterionResult(Guid CriterionId, string? Key, bool Passed,
    decimal NormalizedScore, decimal WeightedContribution, string Explanation);
public sealed record HistoricalExclusion(Guid? CriterionId, string Code, string Explanation);
public sealed record HistoricalLeader(string? QuotationId, string? SupplierKey, decimal? Score,
    IReadOnlyList<string> QuotationsWithSameStoredScore);
public sealed record HistoricalExchangeRate(string SourceCurrency, string TargetCurrency, decimal Rate,
    string RateType, DateOnly PublishedOn, string Source, DateTimeOffset RetrievedAt);

public sealed record HistoricalDistribution(bool CanApprove, decimal TotalPen, IReadOnlyList<string> UncoveredItemIds,
    IReadOnlyList<HistoricalAllocation> Allocations, IReadOnlyList<HistoricalDistributedCandidate> Candidates);
public sealed record HistoricalAllocation(string ItemId, string Description, string QuotationId, string LineId,
    string SupplierName, string SupplierTaxIdentifier, decimal Quantity, string Unit, string OriginalCurrency,
    decimal OriginalUnitPrice, decimal OriginalTotal, decimal PenUnitPrice, decimal AmountPen, decimal Score, int DeliveryLeadTimeDays);
public sealed record HistoricalDistributedCandidate(string ItemId, string QuotationId, string? LineId,
    bool IsEligible, decimal Score, IReadOnlyList<string> Exclusions);
