using SmartQuote.Modules.EvaluationSimulation.Domain.Model.ValueObjects;

namespace SmartQuote.Modules.EvaluationSimulation.Application.Views;

public sealed record DistributedSimulationPreviewView(Guid ScenarioId, int CriteriaVersion, string RequestId,
    DateOnly OperationDate, ExchangeRateView? ExchangeRate, DistributedPin Pin, bool CanUseVariant,
    DistributedPreviewCombination Baseline, DistributedPreviewCombination? Variant, decimal? DifferencePen,
    IReadOnlyList<DistributedCandidate> Candidates, IReadOnlyList<DistributedPreviewIssue> Issues);
