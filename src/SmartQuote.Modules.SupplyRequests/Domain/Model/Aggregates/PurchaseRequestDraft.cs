using SmartQuote.API.Shared.Domain;
using SmartQuote.API.SupplyRequests.Domain.Model.ValueObjects;

namespace SmartQuote.API.SupplyRequests.Domain.Model.Aggregates;

public sealed class PurchaseRequestDraft
{
    public Guid Id { get; private set; }
    public Guid OwnerId { get; private set; }
    public Guid? RecurringRequestId { get; private set; }
    public Guid? SubmittedRequestId { get; private set; }
    public DraftContent Content { get; private set; } = null!;
    public long Version { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    private PurchaseRequestDraft() { }

    public static PurchaseRequestDraft Create(Guid ownerId, DraftContent content, DateTimeOffset now, Guid? recurringRequestId = null)
    {
        content.EnsureValidDraft();
        return new() { Id = recurringRequestId ?? Guid.NewGuid(), OwnerId = ownerId, RecurringRequestId = recurringRequestId,
            Content = content, Version = 1, UpdatedAt = now };
    }

    public void Replace(DraftContent content, DateTimeOffset now)
    {
        EnsureOpen();
        content.EnsureValidDraft();
        Content = content;
        Version++;
        UpdatedAt = now;
    }

    public void RecordSubmission(Guid requestId, DateTimeOffset now)
    {
        EnsureOpen();
        SubmittedRequestId = requestId;
        Version++;
        UpdatedAt = now;
    }

    private void EnsureOpen()
    {
        if (SubmittedRequestId.HasValue) throw new ConflictException("The draft has already been submitted.");
    }
}
