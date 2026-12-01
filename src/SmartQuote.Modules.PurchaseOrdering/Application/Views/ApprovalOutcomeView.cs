namespace SmartQuote.API.PurchaseOrdering.Application.Views;

public sealed record ApprovalOutcomeView(Guid SimulationRunId, string RequestId, string Mode, string Status,
    ApprovalOutcomeAwardView? Award, IReadOnlyList<PurchaseOrderView> Orders);

public sealed record ApprovalOutcomeAwardView(Guid Id, Guid ApprovedBy, DateTimeOffset ApprovedAt, decimal TotalPen,
    long? BudgetVersion, decimal? BudgetAmountPen, decimal? BudgetMarginPen);
