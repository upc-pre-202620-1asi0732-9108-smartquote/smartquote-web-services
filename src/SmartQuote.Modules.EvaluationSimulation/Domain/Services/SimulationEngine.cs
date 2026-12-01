using SmartQuote.Modules.EvaluationSimulation.Domain.Model.Aggregates;
using SmartQuote.Modules.EvaluationSimulation.Domain.Model.Entities;
using SmartQuote.Modules.EvaluationSimulation.Domain.Model.Enums;
using SmartQuote.Modules.EvaluationSimulation.Domain.Model.ValueObjects;
using SmartQuote.API.Shared.Domain;
using System.Globalization;
using System.Text;

namespace SmartQuote.Modules.EvaluationSimulation.Domain.Services;

public class SimulationEngine
{
    public SimulationRun Run(EvaluationScenario scenario, EvaluationDataset dataset, ExchangeRateSnapshot? exchangeRate = null, DateOnly? operationDate = null)
    {
        var fingerprint = InputFingerprint.FromParts(dataset.CalculateFingerprint(exchangeRate, operationDate).Value, scenario.CalculateDefinitionFingerprint().Value);

        var run = SimulationRun.Create(scenario.Id, scenario.Version, fingerprint, dataset.Request, dataset.Quotations, exchangeRate, operationDate);

        foreach (var evaluation in EvaluateCandidates(scenario.Criteria, dataset, exchangeRate, operationDate))
            run.AddEvaluation(evaluation);
        run.DefineRecommendation();
        return run;
    }

    public IReadOnlyList<QuotationEvaluation> EvaluateCandidates(IReadOnlyList<EvaluationCriterion> criteria,
        EvaluationDataset dataset, ExchangeRateSnapshot? exchangeRate, DateOnly? operationDate)
    {
        var evaluations = new List<(QuotationEvaluation Evaluation, CriterionEvaluationInput Input)>();

        foreach (var quotationSnapshot in dataset.Quotations)
        {
            var evaluation = QuotationEvaluation.Create(quotationSnapshot.QuotationId);
            var input = BuildCriterionInput(dataset.Request, quotationSnapshot, exchangeRate);

            ApplyMandatoryCriteria(criteria, input, evaluation);

            if (operationDate.HasValue && quotationSnapshot.ValidUntil.HasValue && quotationSnapshot.ValidUntil < operationDate)
                evaluation.Exclude(new ExclusionReason(null, "QUOTATION_EXPIRED", "La vigencia comercial de la cotización ha vencido."));

            if (quotationSnapshot.SupplierEligibilityStatus != "Enabled" || quotationSnapshot.SupplierAccountId is null)
                evaluation.Exclude(new ExclusionReason(null, "SUPPLIER_NOT_ENABLED",
                    $"El proveedor no está habilitado para nuevas compras (estado: {quotationSnapshot.SupplierEligibilityStatus ?? "sin registro"})."));

            evaluations.Add((evaluation, input));
        }

        ScoreEligibleQuotations(criteria, evaluations);

        foreach (var (evaluation, _) in evaluations)
            evaluation.CalculateTotalScore();

        return evaluations.Select(e => e.Evaluation).ToList();
    }

    private static void ApplyMandatoryCriteria(IReadOnlyList<EvaluationCriterion> criteria, CriterionEvaluationInput input, QuotationEvaluation evaluation)
    {
        foreach (var criterion in criteria.Where(c => c.Mode == CriterionMode.Mandatory))
        {
            var result = criterion.Evaluate(input);

            evaluation.AddCriterionResult(result);

            if (!result.Passed)
                evaluation.Exclude(new ExclusionReason(criterion.Id, "MANDATORY_CRITERION_NOT_MET", result.Explanation));
        }
    }

    private static void ScoreEligibleQuotations(IReadOnlyList<EvaluationCriterion> criteria, List<(QuotationEvaluation Evaluation, CriterionEvaluationInput Input)> evaluations)
    {
        var eligible = evaluations.Where(e => e.Evaluation.IsEligible).ToList();

        foreach (var criterion in criteria.Where(c => c.Mode == CriterionMode.Weighted))
        {
            if (criterion.IsNumeric)
                ScoreNumericCriterion(criterion, eligible);
            else
                ScoreCategoricalCriterion(criterion, eligible);
        }
    }

    private static void ScoreNumericCriterion(
        EvaluationCriterion criterion,
        IReadOnlyList<(QuotationEvaluation Evaluation, CriterionEvaluationInput Input)> eligible)
    {
        var actualValues = eligible.Select(e => criterion.ResolveNumericValue(e.Input)).ToList();
        var resolvedValues = actualValues.Where(v => v.HasValue).Select(v => v!.Value).ToList();

        var min = resolvedValues.Count > 0 ? resolvedValues.Min() : 0m;
        var max = resolvedValues.Count > 0 ? resolvedValues.Max() : 0m;

        for (var i = 0; i < eligible.Count; i++)
        {
            var (evaluation, input) = eligible[i];
            var actual = actualValues[i];

            var normalizedScore = actual switch
            {
                null => 0m,
                _ when max == min => 1m,
                _ => criterion.LowerIsBetter ? (max - actual.Value) / (max - min) : (actual.Value - min) / (max - min)
            };

            evaluation.AddCriterionResult(criterion.BuildResult(input, normalizedScore));
        }
    }

    private static void ScoreCategoricalCriterion(
        EvaluationCriterion criterion,
        IReadOnlyList<(QuotationEvaluation Evaluation, CriterionEvaluationInput Input)> eligible)
    {
        foreach (var (evaluation, input) in eligible)
        {
            var normalizedScore = criterion.ResolvePassed(input) ? 1m : 0m;
            evaluation.AddCriterionResult(criterion.BuildResult(input, normalizedScore));
        }
    }

    private static CriterionEvaluationInput BuildCriterionInput(
        RequestEvaluationSnapshot requestSnapshot,
        QuotationEvaluationSnapshot quotationSnapshot,
        ExchangeRateSnapshot? exchangeRate)
    {
        var technicalValues = new Dictionary<string, QuotationSpecificationSnapshotData>(StringComparer.OrdinalIgnoreCase);

        foreach (var quotationLine in quotationSnapshot.Lines)
        {
            if (quotationLine.SourceRequestedItemId is null)
                continue;

            var requestedItem = requestSnapshot.Items.FirstOrDefault(item =>
                item.SourceRequestedItemId.Equals(quotationLine.SourceRequestedItemId, StringComparison.OrdinalIgnoreCase));
            if (requestedItem is null)
                continue;

            foreach (var requirement in requestedItem.Requirements.Where(requirement => requirement.SourceRequirementId is not null))
            {
                var matches = quotationLine.Specifications.Where(candidate =>
                    NormalizeTechnicalName(candidate.Name) == NormalizeTechnicalName(requirement.Name)).ToList();
                if (matches.Count == 1)
                    technicalValues[requirement.SourceRequirementId!] = matches[0];
            }
        }

        var originalTotal = quotationSnapshot.TotalPrice();
        var comparableTotal = exchangeRate?.Convert(originalTotal) ?? originalTotal;

        if (comparableTotal.Currency != "PEN")
            throw new DomainException($"Quotation currency '{comparableTotal.Currency}' requires an official conversion rate before simulation.");

        return new CriterionEvaluationInput(
            comparableTotal.Amount,
            quotationSnapshot.DeliveryLeadTimeDays,
            technicalValues);
    }

    private static string NormalizeTechnicalName(string name)
    {
        var decomposed = name.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var plain = new string(decomposed.Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            .Select(ch => char.IsLetterOrDigit(ch) ? ch : ' ').ToArray());
        var tokens = plain.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(token => token is not ("minima" or "minimo" or "maxima" or "maximo" or "cruda" or "crude" or "contenido" or "porcentaje" or "de"))
            .Select(token => token == "protein" ? "proteina" : token);
        return string.Join(' ', tokens);
    }
}
