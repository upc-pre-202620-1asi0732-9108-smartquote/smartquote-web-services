using SmartQuote.API.Shared.Domain;
using SmartQuote.Modules.EvaluationSimulation.Domain.Model.Aggregates;
using SmartQuote.Modules.EvaluationSimulation.Domain.Model.Enums;
using SmartQuote.Modules.EvaluationSimulation.Domain.Model.ValueObjects;

namespace SmartQuote.Modules.EvaluationSimulation.Domain.Services;

/// <summary>US21: full-quantity, one-winner-per-item evaluation; not quantity splitting or a global optimizer.</summary>
public sealed class DistributedSimulationEngine(SimulationEngine scorer)
{
    public DistributedSimulationResult Evaluate(EvaluationScenario scenario, EvaluationDataset dataset, ExchangeRateSnapshot? rate, DateOnly today)
    {
        if (CountCurrent(dataset, today) < 2)
            throw new DomainException("At least two current verified quotations are required.");
        return EvaluateCore(scenario, dataset, rate, today, null).Automatic;
    }

    public DistributedSimulationPreview Preview(EvaluationScenario scenario, EvaluationDataset dataset,
        ExchangeRateSnapshot? rate, DateOnly today, DistributedPin pin)
    {
        pin.EnsureReferences(dataset.Request.Items.Select(item => item.SourceRequestedItemId),
            dataset.Quotations.Select(quote => quote.QuotationId));

        var (automatic, pinned) = EvaluateCore(scenario, dataset, rate, today, pin);
        var issues = new List<DistributedPreviewIssue>();
        var hasEnoughCurrent = CountCurrent(dataset, today) >= 2;
        if (!hasEnoughCurrent)
            issues.Add(new("INSUFFICIENT_CURRENT_QUOTATIONS", null, "Se requieren al menos dos cotizaciones verificadas y vigentes."));
        if (pinned is null)
        {
            var candidate = automatic.Candidates.Single(c => c.ItemId == pin.RequestedItemId && c.QuotationId == pin.QuotationId);
            issues.AddRange(candidate.Exclusions.Select(reason => new DistributedPreviewIssue("PIN_INELIGIBLE", pin.RequestedItemId, reason)));
        }
        foreach (var id in automatic.UncoveredItemIds.Where(id => id != pin.RequestedItemId))
            issues.Add(new("ITEM_NOT_COVERED", id, "Ninguna cotización elegible cubre por completo este ítem."));

        var baseline = new DistributedPreviewCombination(automatic.CanApprove && hasEnoughCurrent,
            automatic.Allocations, automatic.UncoveredItemIds, automatic.TotalPen);
        if (!baseline.IsComplete || pinned is null)
            return new(pin, false, baseline, null, null, automatic.Candidates, issues);

        var selected = automatic.Allocations.Select(a => a.RequestedItemId == pin.RequestedItemId ? pinned : a).ToArray();
        var total = selected.Sum(a => a.AmountPen);
        return new(pin, true, baseline, new(true, selected, [], total), total - automatic.TotalPen, automatic.Candidates, []);
    }

    private static int CountCurrent(EvaluationDataset dataset, DateOnly today) =>
        dataset.Quotations.Count(q => !q.ValidUntil.HasValue || q.ValidUntil >= today);

    private (DistributedSimulationResult Automatic, DistributedAllocation? Pinned) EvaluateCore(EvaluationScenario scenario,
        EvaluationDataset dataset, ExchangeRateSnapshot? rate, DateOnly today, DistributedPin? pin)
    {
        if (dataset.Request.Items.Count < 2) throw new DomainException("Distributed purchasing requires at least two requested items.");
        var allocations = new List<DistributedAllocation>();
        var candidates = new List<DistributedCandidate>();
        var uncovered = new List<string>();
        DistributedAllocation? pinned = null;
        foreach (var item in dataset.Request.Items)
        {
            var applicable = scenario.Criteria.Where(c => c.Category != CriterionCategory.TechnicalCompliance ||
                item.Requirements.Any(r => r.SourceRequirementId == c.TargetField)).ToList();
            foreach (var requirement in item.Requirements.Where(r => r.IsMandatory))
                if (!applicable.Any(c => c.Mode == CriterionMode.Mandatory && c.TargetField == requirement.SourceRequirementId &&
                    c.Operator == requirement.Operator && c.ExpectedValue == requirement.ExpectedValue && c.UnitOfMeasure == requirement.UnitOfMeasure))
                    throw new DomainException("Every mandatory item requirement must be represented by the current scenario.");
            if (applicable.Where(c => c.Mode == CriterionMode.Weighted).Sum(c => c.Weight) != 100)
                throw new DomainException("Distributed scenarios must have 100% comparable commercial weights for every item; use technical requirements as mandatory constraints.");
            var scopedRequest = new RequestEvaluationSnapshot(dataset.Request.RequestId, dataset.Request.Version,
                dataset.Request.RequiredDate, dataset.Request.Priority, [item], dataset.Request.CapturedAt, dataset.Request.TechnicalRevision);
            var eligibleQuotes = new List<QuotationEvaluationSnapshot>();
            foreach (var q in dataset.Quotations)
            {
                var matches = q.Lines.Where(l => l.SourceRequestedItemId == item.SourceRequestedItemId).ToList();
                var reasons = new List<string>();
                if (matches.Count != 1) reasons.Add("Se requiere exactamente una línea verificada y asociada a este ítem.");
                else
                {
                    if (matches[0].Quantity < item.Quantity) reasons.Add("La cantidad ofertada no cubre íntegramente la cantidad solicitada.");
                    if (!matches[0].UnitOfMeasure.Trim().Equals(item.UnitOfMeasure.Trim(), StringComparison.OrdinalIgnoreCase)) reasons.Add("La unidad no coincide; no se realizan conversiones implícitas.");
                }
                if (reasons.Count > 0) { candidates.Add(new(item.SourceRequestedItemId, q.QuotationId, matches.FirstOrDefault()?.SourceQuotationLineId, false, 0, reasons)); continue; }
                var line = matches[0];
                eligibleQuotes.Add(new(q.QuotationId, q.Version, q.SupplierId, q.SupplierBusinessName, q.SupplierTaxIdentifier, q.Currency,
                    q.DeliveryLeadTimeDays, q.VerifiedAt, [new(line.SourceQuotationLineId, line.SourceRequestedItemId, line.LineNumber,
                        line.Description, item.Quantity, line.UnitOfMeasure, line.UnitPrice, line.Specifications)], q.CapturedAt,
                    q.SupplierAccountId, q.SupplierEligibilityStatus, q.SupplierEligibilityVersion, q.ValidUntil));
            }
            var scored = scorer.EvaluateCandidates(applicable, new(scopedRequest, eligibleQuotes), rate, today);
            foreach (var e in scored) candidates.Add(new(item.SourceRequestedItemId, e.QuotationId,
                eligibleQuotes.Single(q => q.QuotationId == e.QuotationId).Lines[0].SourceQuotationLineId, e.IsEligible,
                e.TotalScore.Value, e.ExclusionReasons.Select(r => r.Explanation).ToList()));
            var ranked = scored.Where(e => e.IsEligible).OrderByDescending(e => e.TotalScore.Value)
                .ThenBy(e => e.QuotationId, StringComparer.Ordinal).ToArray();
            if (ranked.Length == 0) { uncovered.Add(item.SourceRequestedItemId); continue; }
            var winner = ranked[0];
            var winningQuote = eligibleQuotes.Single(q => q.QuotationId == winner.QuotationId);
            var automatic = Allocate(item, winningQuote, winner.TotalScore.Value, rate);
            allocations.Add(automatic);
            if (pin?.RequestedItemId == item.SourceRequestedItemId)
            {
                var chosen = ranked.SingleOrDefault(e => e.QuotationId == pin.QuotationId);
                if (chosen is not null)
                    pinned = chosen == winner ? automatic : Allocate(item,
                        eligibleQuotes.Single(q => q.QuotationId == chosen.QuotationId), chosen.TotalScore.Value, rate);
            }
        }
        return (new(uncovered.Count == 0, uncovered, allocations, candidates, allocations.Sum(a => a.AmountPen)), pinned);
    }

    private static DistributedAllocation Allocate(RequestItemSnapshotData item, QuotationEvaluationSnapshot quote,
        decimal score, ExchangeRateSnapshot? rate)
    {
        var line = quote.Lines[0];
        var unitPen = quote.Currency == "PEN" ? line.UnitPrice : rate?.Rate * line.UnitPrice
            ?? throw new DomainException("USD requires preserved official exchange-rate evidence.");
        return new(item.SourceRequestedItemId, quote.QuotationId, line.SourceQuotationLineId!, quote.SupplierAccountId!.Value,
            quote.SupplierEligibilityVersion, quote.SupplierBusinessName, quote.SupplierTaxIdentifier, item.Description, item.Quantity,
            item.UnitOfMeasure, quote.Currency, line.UnitPrice, item.Quantity * line.UnitPrice, unitPen,
            decimal.Round(item.Quantity * unitPen, 4, MidpointRounding.AwayFromZero), score, quote.DeliveryLeadTimeDays);
    }
}
