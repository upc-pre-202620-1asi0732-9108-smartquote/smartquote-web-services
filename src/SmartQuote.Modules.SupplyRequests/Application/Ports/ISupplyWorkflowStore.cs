using SmartQuote.API.SupplyRequests.Domain.Model.Aggregates;
using SmartQuote.API.SupplyRequests.Domain.Model.ValueObjects;

namespace SmartQuote.API.SupplyRequests.Application.Ports;

public interface IRequestUserDirectory
{
    Task<bool> IsActiveInRoleAsync(Guid userId, string role, CancellationToken ct = default);
}

public interface IScheduleLease : IAsyncDisposable
{
    RecurringRequestSchedule Schedule { get; }
    Task CommitAsync(CancellationToken ct);
}

public interface ISupplyWorkflowStore
{
    Task<TechnicalClarification?> GetClarificationAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<TechnicalClarification>> ListClarificationsAsync(Guid? requestId, Guid? recipientId, string? status, int page, int pageSize, CancellationToken ct);
    void AddClarification(TechnicalClarification clarification);
    Task<RequirementProposal?> GetProposalAsync(Guid clarificationId, Guid id, CancellationToken ct);
    Task<IReadOnlyList<RequirementProposal>> ListProposalsAsync(Guid clarificationId, int skip, int take, CancellationToken ct);
    Task<bool> HasPendingProposalAsync(PurchaseRequestId requestId, Guid itemId, Guid requirementId, CancellationToken ct);
    void AddProposal(RequirementProposal proposal);
    void AddSchedule(RecurringRequestSchedule schedule);
    Task<IReadOnlyList<RecurringRequestSchedule>> ListSchedulesAsync(Guid owner, int page, int pageSize, CancellationToken ct);
    Task<RecurringRequestSchedule?> GetScheduleAsync(Guid id, CancellationToken ct);
    Task<RecurringRequestSchedule?> GetScheduleForOccurrenceAsync(Guid occurrenceId, CancellationToken ct);
    Task<IReadOnlyList<Guid>> GetDueScheduleIdsAsync(DateTimeOffset now, int limit, CancellationToken ct);
    Task<IScheduleLease> LockScheduleAsync(Guid id, CancellationToken ct);
}
