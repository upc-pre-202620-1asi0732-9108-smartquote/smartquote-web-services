using System.Text.Json;
using SmartQuote.API.Shared.Domain;
using SmartQuote.Modules.EvaluationSimulation.Application.Ports;
using SmartQuote.Modules.EvaluationSimulation.Application.Views;
using SmartQuote.Modules.EvaluationSimulation.Domain.Model.ValueObjects;

namespace SmartQuote.Modules.EvaluationSimulation.Application;

/// <summary>Projects an execution as it was persisted, independently of present-day approval validity.</summary>
public sealed class HistoricalSimulationReader(ISimulationRunRepository runs, IEvaluationScenarioRepository scenarios)
{
    public async Task<HistoricalSimulationView> ReadAsync(Guid id, CancellationToken ct)
    {
        var run = await runs.GetByIdAsync(new(id), ct) ?? throw new NotFoundException("Simulation was not found.");
        var request = run.RequestSnapshot;
        var scenario = await scenarios.GetByIdAsync(run.ScenarioId, ct);
        var hasDefinition = scenario is not null && scenario.Version == run.CriteriaVersion &&
            scenario.RequestId == request.RequestId;
        HistoricalCriterion[] criteria = hasDefinition
            ? scenario!.Criteria.OrderBy(criterion => criterion.DisplayOrder).Select(criterion => new HistoricalCriterion(
                criterion.Id.Value, $"{criterion.Category}:{criterion.Mode}:{criterion.TargetField.Trim().ToLowerInvariant()}",
                criterion.Name, criterion.Category.ToString(), criterion.Mode.ToString(), criterion.TargetField,
                criterion.Operator.ToString(), criterion.ExpectedValue, criterion.UnitOfMeasure, criterion.Weight)).ToArray()
            : [];
        var criteriaById = criteria.ToDictionary(c => c.Id);
        var evaluations = run.Evaluations.ToDictionary(evaluation => evaluation.QuotationId, StringComparer.Ordinal);
        var rate = run.ExchangeRate;
        var quotations = run.QuotationSnapshots.OrderBy(q => q.QuotationId, StringComparer.Ordinal).Select(q =>
        {
            evaluations.TryGetValue(q.QuotationId, out var e);
            var originalTotal = q.TotalPrice();
            var pen = originalTotal.Currency == "PEN" ? originalTotal.Amount :
                rate is not null && rate.SourceCurrency == originalTotal.Currency && rate.TargetCurrency == "PEN"
                    ? rate.Convert(originalTotal).Amount : (decimal?)null;
            // Historical runs without the business date can still report an exclusion actually captured by the engine.
            bool? expired = q.ValidUntil.HasValue && run.OperationDate.HasValue
                ? q.ValidUntil.Value < run.OperationDate.Value
                : e?.ExclusionReasons.Any(reason => reason.Code == "QUOTATION_EXPIRED");
            return new HistoricalQuote(q.QuotationId, q.Version, q.SupplierAccountId?.ToString() ?? q.SupplierId,
                q.SupplierBusinessName, q.SupplierTaxIdentifier, q.SupplierEligibilityStatus, q.SupplierEligibilityVersion,
                q.ValidUntil, expired, originalTotal.Currency, originalTotal.Amount, pen, q.DeliveryLeadTimeDays,
                e is null ? (run.Distribution is null ? "NotEvaluated" : "EvaluatedByItem") : !e.IsEligible ? "Excluded" : e.Rank.HasValue ? "Ranked" : "NotRanked",
                e?.Rank, e is { IsEligible: true } ? e.TotalScore.Value : null,
                e?.CriterionResults.Select(r => new HistoricalCriterionResult(r.CriterionId.Value,
                    criteriaById.GetValueOrDefault(r.CriterionId.Value)?.Key, r.Passed, r.NormalizedScore,
                    r.WeightedContribution, r.Explanation)).OrderBy(r => r.Key).ThenBy(r => r.CriterionId).ToArray() ?? [],
                e?.ExclusionReasons.Select(r => new HistoricalExclusion(r.CriterionId?.Value, r.Code, r.Explanation)).ToArray() ?? [],
                q.Lines.OrderBy(l => l.LineNumber).Select(l => new HistoricalQuoteLine(l.SourceQuotationLineId,
                    l.SourceRequestedItemId, l.LineNumber, l.Description, l.Quantity, l.UnitOfMeasure, l.UnitPrice)).ToArray());
        }).ToArray();

        var winningQuote = quotations.FirstOrDefault(q => q.QuotationId == run.Recommendation?.QuotationId);
        var leader = new HistoricalLeader(run.Recommendation?.QuotationId, winningQuote?.SupplierKey,
            run.Recommendation?.Score.Value, winningQuote?.Score is { } score
                ? quotations.Where(q => q.Rank.HasValue && q.Score == score)
                    .OrderBy(q => q.Rank).Select(q => q.QuotationId).ToArray() : []);
        var distribution = run.Distribution;
        return new HistoricalSimulationView(run.Id.Value, run.ScenarioId.Value, run.CriteriaVersion, request.RequestId,
            request.TechnicalRevision, run.Mode, run.InputFingerprint.Value, run.ExecutedAt, run.OperationDate,
            RequestSignature(request), hasDefinition, criteria, quotations,
            rate is null ? null : new(rate.SourceCurrency, rate.TargetCurrency, rate.Rate, rate.RateType,
                rate.PublishedOn, rate.Source, rate.RetrievedAt),
            leader, distribution is null ? null : new(distribution.CanApprove, distribution.TotalPen, distribution.UncoveredItemIds,
                distribution.Allocations.Select(a => new HistoricalAllocation(a.RequestedItemId, a.Description, a.QuotationId,
                    a.QuotationLineId, a.SupplierBusinessName, a.SupplierTaxIdentifier, a.Quantity, a.UnitOfMeasure, a.OriginalCurrency,
                    a.OriginalUnitPrice, a.OriginalTotal, a.UnitPricePen, a.AmountPen, a.Score, a.DeliveryLeadTimeDays)).ToArray(),
                distribution.Candidates.Select(c => new HistoricalDistributedCandidate(c.ItemId, c.QuotationId, c.LineId,
                    c.IsEligible, c.Score, c.Exclusions)).ToArray()));
    }

    private static string RequestSignature(RequestEvaluationSnapshot request) =>
        InputFingerprint.FromParts(JsonSerializer.Serialize(new
        {
            request.RequiredDate,
            request.Priority,
            Items = request.Items.OrderBy(i => i.LineNumber).Select(i => new
            {
                i.SourceRequestedItemId, i.LineNumber, i.Description, i.Quantity, i.UnitOfMeasure,
                Requirements = i.Requirements.OrderBy(r => r.SourceRequirementId, StringComparer.Ordinal)
                    .ThenBy(r => r.Name, StringComparer.Ordinal).ThenBy(r => r.ExpectedValue, StringComparer.Ordinal)
            })
        })).Value;
}
