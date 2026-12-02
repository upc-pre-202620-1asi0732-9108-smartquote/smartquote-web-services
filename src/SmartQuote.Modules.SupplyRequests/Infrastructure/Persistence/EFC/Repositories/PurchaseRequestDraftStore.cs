using Microsoft.EntityFrameworkCore;
using SmartQuote.API.SupplyRequests.Application.Ports;
using SmartQuote.API.SupplyRequests.Domain.Model.Aggregates;
using SmartQuote.API.SupplyRequests.Infrastructure.Persistence.EFC.Configuration;

namespace SmartQuote.API.SupplyRequests.Infrastructure.Persistence.EFC.Repositories;

public sealed class PurchaseRequestDraftStore(SupplyRequestsDbContext db) : IPurchaseRequestDraftStore
{
    public Task<PurchaseRequestDraft?> FindAsync(Guid id, Guid ownerId, CancellationToken ct) =>
        db.PurchaseRequestDrafts.SingleOrDefaultAsync(d => d.Id == id && d.OwnerId == ownerId, ct);

    public async Task<IReadOnlyList<PurchaseRequestDraft>> ListOpenManualAsync(Guid ownerId, int skip, int take, CancellationToken ct) =>
        await db.PurchaseRequestDrafts.AsNoTracking()
            .Where(d => d.OwnerId == ownerId && d.RecurringRequestId == null && d.SubmittedRequestId == null)
            .OrderByDescending(d => d.UpdatedAt).ThenBy(d => d.Id).Skip(skip).Take(take).ToListAsync(ct);

    public void Add(PurchaseRequestDraft draft) => db.PurchaseRequestDrafts.Add(draft);
    public void Remove(PurchaseRequestDraft draft) => db.PurchaseRequestDrafts.Remove(draft);
}
