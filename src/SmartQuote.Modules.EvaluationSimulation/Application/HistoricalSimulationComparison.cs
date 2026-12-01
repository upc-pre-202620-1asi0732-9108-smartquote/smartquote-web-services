using System.Globalization;
using SmartQuote.API.Shared.Domain;
using SmartQuote.Modules.EvaluationSimulation.Application.Views;

namespace SmartQuote.Modules.EvaluationSimulation.Application;

public sealed class HistoricalSimulationComparison(HistoricalSimulationReader history)
{
    public async Task<SimulationComparisonView> CompareAsync(Guid baseRunId, Guid targetRunId, CancellationToken ct)
    {
        var origin = await history.ReadAsync(baseRunId, ct);
        var target = baseRunId == targetRunId ? origin : await history.ReadAsync(targetRunId, ct);
        return Compare(origin, target);
    }

    public static SimulationComparisonView Compare(HistoricalSimulationView origin, HistoricalSimulationView target)
    {
        if (origin.RequestId != target.RequestId)
            throw new DomainException("Only simulations for the same purchase request can be compared.");
        if (origin.Mode != "SingleSupplier" || target.Mode != "SingleSupplier")
            throw new DomainException("Ranking comparison applies only to single-supplier simulations.");

        var differences = new List<SimulationInputDifference>();
        if (origin.TechnicalRevision != target.TechnicalRevision)
            differences.Add(new("TECHNICAL_REVISION_CHANGED", "Cambió la revisión técnica de la solicitud.", null,
                Number(origin.TechnicalRevision), Number(target.TechnicalRevision)));
        if (origin.RequestSignature != target.RequestSignature)
            differences.Add(new("REQUEST_INPUTS_CHANGED", "Cambiaron los ítems, requisitos o condiciones de la solicitud."));
        if (RateBasis(origin.ExchangeRate) != RateBasis(target.ExchangeRate))
            differences.Add(new("EXCHANGE_RATE_CHANGED", "Cambió la evidencia cambiaria utilizada.", null,
                DescribeRate(origin.ExchangeRate), DescribeRate(target.ExchangeRate)));
        if (!origin.HasCriteriaDefinition || !target.HasCriteriaDefinition)
            differences.Add(new("CRITERIA_UNAVAILABLE", "No se conserva una definición exacta de los criterios para ambas ejecuciones."));

        var baseCriteria = Definitions(origin);
        var targetCriteria = Definitions(target);
        var keys = baseCriteria.Keys.Union(targetCriteria.Keys).Order(StringComparer.Ordinal).ToArray();
        var weights = new List<CriterionWeightComparison>(keys.Length);
        foreach (var key in keys)
        {
            var old = baseCriteria.GetValueOrDefault(key);
            var next = targetCriteria.GetValueOrDefault(key);
            if (origin.HasCriteriaDefinition && target.HasCriteriaDefinition && !SameRule(old, next))
                differences.Add(new("CRITERION_RULE_CHANGED", $"Cambió la definición del criterio {next?.Name ?? old?.Name}.", null,
                    DescribeRule(old), DescribeRule(next)));
            weights.Add(new(key, next?.Name ?? old!.Name, old?.Weight, next?.Weight));
        }
        var weightsChanged = weights.Any(w => w.BaseWeight.HasValue && w.TargetWeight.HasValue && w.BaseWeight != w.TargetWeight);

        var baseQuotes = origin.Quotations.ToDictionary(q => q.QuotationId, StringComparer.Ordinal);
        var targetQuotes = target.Quotations.ToDictionary(q => q.QuotationId, StringComparer.Ordinal);
        if (baseQuotes.Count == 0 || targetQuotes.Count == 0)
            differences.Add(new("QUOTATION_SNAPSHOTS_UNAVAILABLE", "No se conservan cotizaciones para una de las ejecuciones."));
        var rows = baseQuotes.Keys.Union(targetQuotes.Keys).Order(StringComparer.Ordinal).Select(id =>
        {
            var old = baseQuotes.GetValueOrDefault(id);
            var next = targetQuotes.GetValueOrDefault(id);
            CompareInputs(id, old, next, differences);
            var supplier = next ?? old!;
            return (Supplier: supplier, Quote: CompareQuotation(id, old, next, weights));
        }).ToArray();
        var suppliers = rows.GroupBy(row => row.Supplier.SupplierKey, StringComparer.Ordinal)
            .Select(group => new SupplierSimulationComparison(group.Key, group.First().Supplier.SupplierName,
                group.First().Supplier.SupplierTaxIdentifier, group.Select(row => row.Quote).ToArray()))
            .OrderBy(group => group.SupplierName, StringComparer.OrdinalIgnoreCase).ThenBy(group => group.SupplierKey).ToArray();
        return new(origin.RunId, target.RunId, origin.RequestId, origin.CriteriaVersion, target.CriteriaVersion,
            differences.Count == 0 && weightsChanged, weightsChanged, differences.Count > 0
                ? "El cambio de posición no se puede atribuir exclusivamente a los pesos porque las entradas difieren o falta evidencia histórica."
                : null,
            differences, origin.Leader, target.Leader, origin.Leader.QuotationId != target.Leader.QuotationId,
            origin.Leader.SupplierKey != target.Leader.SupplierKey, weights, suppliers);
    }

    private static Dictionary<string, HistoricalCriterion> Definitions(HistoricalSimulationView run) =>
        run.Criteria.ToDictionary(c => c.Key, StringComparer.Ordinal);

    private static bool SameRule(HistoricalCriterion? left, HistoricalCriterion? right) =>
        left is not null && right is not null && left.Operator == right.Operator &&
        string.Equals(left.ExpectedValue.Trim(), right.ExpectedValue.Trim(), StringComparison.OrdinalIgnoreCase) &&
        string.Equals(left.Unit.Trim(), right.Unit.Trim(), StringComparison.OrdinalIgnoreCase);

    private static string? DescribeRule(HistoricalCriterion? criterion) =>
        criterion is null ? null : $"{criterion.Key}: {criterion.Operator} {criterion.ExpectedValue} {criterion.Unit}".TrimEnd();

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static (string From, string To, decimal Rate, string Type, DateOnly PublishedOn, string Source)? RateBasis(HistoricalExchangeRate? rate) =>
        rate is null ? null : (rate.SourceCurrency, rate.TargetCurrency, rate.Rate, rate.RateType, rate.PublishedOn, rate.Source);
    private static string? DescribeRate(HistoricalExchangeRate? rate) => rate is null ? null :
        FormattableString.Invariant($"{rate.SourceCurrency}/{rate.TargetCurrency} {rate.Rate} {rate.RateType} {rate.PublishedOn:yyyy-MM-dd} {rate.Source}");

    private static void CompareInputs(string id, HistoricalQuote? left, HistoricalQuote? right, List<SimulationInputDifference> differences)
    {
        if (left is null)
        {
            differences.Add(new("QUOTATION_ADDED", "La cotización aparece solo en la ejecución comparada.", id, null, Number(right!.Version)));
            return;
        }
        if (right is null)
        {
            differences.Add(new("QUOTATION_REMOVED", "La cotización aparece solo en la ejecución base.", id, Number(left.Version)));
            return;
        }
        if (left.Version != right.Version)
            differences.Add(new("QUOTATION_VERSION_CHANGED", "Cambió la versión guardada de la cotización.", id,
                Number(left.Version), Number(right.Version)));
        else if (left.OriginalCurrency != right.OriginalCurrency || left.OriginalTotal != right.OriginalTotal ||
                 left.DeliveryLeadTimeDays != right.DeliveryLeadTimeDays)
            differences.Add(new("QUOTATION_INPUTS_CHANGED", "Cambiaron el precio, la moneda o el plazo guardado.", id));
        if (left.SupplierEligibility is null || right.SupplierEligibility is null)
            differences.Add(new("SUPPLIER_ELIGIBILITY_UNAVAILABLE", "Falta evidencia histórica de la habilitación del proveedor.", id));
        if ((left.OriginalCurrency != "PEN" && left.ComparableTotalPen is null) ||
            (right.OriginalCurrency != "PEN" && right.ComparableTotalPen is null))
            differences.Add(new("QUOTE_CONVERSION_UNAVAILABLE", "Falta el tipo de cambio histórico de la oferta.", id));
        if (left.SupplierKey != right.SupplierKey || left.SupplierEligibility != right.SupplierEligibility ||
            left.SupplierEligibilityVersion != right.SupplierEligibilityVersion)
            differences.Add(new("SUPPLIER_ELIGIBILITY_CHANGED", "Cambió la habilitación o el proveedor de la oferta.", id,
                left.SupplierEligibility, right.SupplierEligibility));
        if (left.ValidUntil != right.ValidUntil || left.IsExpired != right.IsExpired)
            differences.Add(new("COMMERCIAL_VALIDITY_CHANGED", "La vigencia comercial que se aplicó es distinta.", id));
        if (left.Status != right.Status || !left.Exclusions.Select(e => e.Code).Order().SequenceEqual(right.Exclusions.Select(e => e.Code).Order()))
            differences.Add(new("ELIGIBILITY_OUTCOME_CHANGED", "Cambió el resultado de elegibilidad guardado.", id, left.Status, right.Status));
    }

    private static QuotationSimulationComparison CompareQuotation(string id, HistoricalQuote? left,
        HistoricalQuote? right, IReadOnlyList<CriterionWeightComparison> weights)
    {
        var baseResults = Contributions(left);
        var targetResults = Contributions(right);
        var contributions = weights.Where(w => baseResults.ContainsKey(w.Key) || targetResults.ContainsKey(w.Key))
            .Select(w =>
            {
                var old = baseResults.GetValueOrDefault(w.Key);
                var next = targetResults.GetValueOrDefault(w.Key);
                return new CriterionContributionComparison(w.Key, w.Name, old, next, next - old);
            }).ToArray();
        return new(id, left?.Status ?? "Absent", right?.Status ?? "Absent", left?.Rank, right?.Rank,
            left?.Rank - right?.Rank, left?.Score, right?.Score, right?.Score - left?.Score, contributions,
            left?.Exclusions ?? [], right?.Exclusions ?? []);
    }

    private static Dictionary<string, decimal?> Contributions(HistoricalQuote? quote) => quote?.Criteria
        .Where(c => c.Key is not null)
        .ToDictionary(c => c.Key!, c => (decimal?)c.WeightedContribution, StringComparer.Ordinal)
        ?? new(StringComparer.Ordinal);
}
