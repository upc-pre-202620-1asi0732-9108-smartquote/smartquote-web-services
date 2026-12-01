using SmartQuote.API.SupplyRequests.Domain.Model.Aggregates;

namespace SmartQuote.API.SupplyRequests.Application.Ports;

public interface IPurchaseRequestDraftStore
{
    Task<PurchaseRequestDraft?> FindAsync(Guid id, Guid ownerId, CancellationToken ct);
    Task<IReadOnlyList<PurchaseRequestDraft>> ListOpenManualAsync(Guid ownerId, int skip, int take, CancellationToken ct);
    void Add(PurchaseRequestDraft draft);
    void Remove(PurchaseRequestDraft draft);
}
