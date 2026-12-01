using SmartQuote.API.PurchaseOrdering.Application;
using SmartQuote.API.PurchaseOrdering.Application.Ports;
using SmartQuote.API.PurchaseOrdering.Application.Views;
using SmartQuote.API.Shared.Application.Security;
using SmartQuote.API.Shared.Domain;
using SmartQuote.Modules.EvaluationSimulation.Application.OutboundServices;

namespace SmartQuote.Modules.PurchaseOrdering.Application;

public sealed class PurchaseApprovalOutcomeService(ISavedSimulationReferenceReader simulations,
    IPurchaseAwardStore awards, ICurrentUser user)
{
    public async Task<ApprovalOutcomeView> ReadAsync(Guid runId, CancellationToken ct)
    {
        if (!user.IsInRole(SmartQuoteRoles.PurchaseManager)) throw new UnauthorizedAccessException();
        var simulation = await simulations.FindAsync(runId, ct) ?? throw new NotFoundException("Simulation was not found.");
        var award = await awards.BySimulationAsync(runId, ct);
        if (award is null)
            return new(runId, simulation.RequestId, simulation.Mode, "NotConfirmed", null, []);

        var issuedOrders = await awards.OrdersAsync(award.Id, ct);
        if (issuedOrders.Count == 0)
            throw new ConflictException("The persisted purchase award has no linked orders.", "purchase_award_incomplete");

        var summary = new ApprovalOutcomeAwardView(award.Id, award.ApprovedBy, award.ApprovedAt, award.TotalPen,
            award.BudgetVersion, award.BudgetAmountPen, award.BudgetMarginPen);
        return new(runId, simulation.RequestId, simulation.Mode, "Issued", summary,
            issuedOrders.Select(PurchaseOrderApplicationService.ToView).ToArray());
    }
}
