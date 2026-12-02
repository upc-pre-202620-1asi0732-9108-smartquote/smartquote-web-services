using SmartQuote.API.Shared.Domain;

namespace SmartQuote.Modules.EvaluationSimulation.Domain.Model.ValueObjects;

public sealed record DistributedPin(string RequestedItemId, string QuotationId)
{
    public void EnsureReferences(IEnumerable<string> itemIds, IEnumerable<string> quotationIds)
    {
        if (!itemIds.Contains(RequestedItemId))
            throw new NotFoundException("The pinned item does not belong to the scenario's request.");
        if (!quotationIds.Contains(QuotationId))
            throw new NotFoundException("The pinned quotation is not verified for the scenario's request.");
    }
}

public sealed record DistributedPreviewIssue(string Code, string? RequestedItemId, string Message);
public sealed record DistributedPreviewCombination(bool IsComplete, IReadOnlyList<DistributedAllocation> Allocations,
    IReadOnlyList<string> UncoveredItemIds, decimal TotalPen);
public sealed record DistributedSimulationPreview(DistributedPin Pin, bool CanUseVariant, DistributedPreviewCombination Baseline,
    DistributedPreviewCombination? Variant, decimal? DifferencePen, IReadOnlyList<DistributedCandidate> Candidates,
    IReadOnlyList<DistributedPreviewIssue> Issues);
