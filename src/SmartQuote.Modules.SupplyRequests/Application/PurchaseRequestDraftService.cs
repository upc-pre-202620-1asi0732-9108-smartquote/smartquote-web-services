using SmartQuote.API.Shared.Application.Security;
using SmartQuote.API.Shared.Domain;
using SmartQuote.API.SupplyRequests.Application.Ports;
using SmartQuote.API.SupplyRequests.Domain.Model.Aggregates;
using SmartQuote.API.SupplyRequests.Domain.Model.Commands;
using SmartQuote.API.SupplyRequests.Domain.Model.Enums;
using SmartQuote.API.SupplyRequests.Domain.Model.ValueObjects;

namespace SmartQuote.API.SupplyRequests.Application;

public sealed record PurchaseRequestDraftView(Guid DraftId, Guid? RequestId, Guid? ScheduleOccurrenceId,
    string Status, long Version, DateTimeOffset UpdatedAt, DraftContent Content);

public sealed class PurchaseRequestDraftService(
    IPurchaseRequestDraftStore drafts, IPurchaseRequestRepository requests, ISupplyWorkflowStore workflow,
    ISupplyRequestsUnitOfWork unitOfWork, IRequestUserDirectory users, ICurrentUser actor,
    TimeProvider clock, IDomainEventDispatcher events)
{
    public async Task<PurchaseRequestDraftView> CreateAsync(DraftContent content, CancellationToken ct)
    {
        await RequireSpecialistAsync(ct);
        var draft = PurchaseRequestDraft.Create(actor.UserId, content, clock.GetUtcNow());
        drafts.Add(draft);
        await unitOfWork.CompleteAsync(ct);
        return ManualView(draft);
    }

    public async Task<IReadOnlyList<PurchaseRequestDraftView>> ListAsync(int page, int pageSize, CancellationToken ct)
    {
        await RequireSpecialistAsync(ct);
        if (page < 1 || pageSize is < 1 or > 100 || page > int.MaxValue / pageSize)
            throw new ArgumentException("Invalid draft pagination.");
        return (await drafts.ListOpenManualAsync(actor.UserId, (page - 1) * pageSize, pageSize, ct)).Select(ManualView).ToArray();
    }

    public async Task<PurchaseRequestDraftView> GetAsync(Guid id, CancellationToken ct) =>
        ManualView(await LoadManualAsync(id, ct));

    public async Task<PurchaseRequestDraftView> EditAsync(Guid id, DraftContent content, long expectedVersion, CancellationToken ct)
    {
        var draft = await LoadManualAsync(id, ct);
        RequestCollaborationService.CheckVersion(draft.Version, expectedVersion);
        draft.Replace(content, clock.GetUtcNow());
        await unitOfWork.CompleteAsync(ct);
        return ManualView(draft);
    }

    public async Task<Guid> SubmitAsync(Guid id, long expectedVersion, CancellationToken ct)
    {
        var draft = await LoadManualAsync(id, ct);
        if (draft.SubmittedRequestId is { } submitted) return submitted;
        RequestCollaborationService.CheckVersion(draft.Version, expectedVersion);
        var now = clock.GetUtcNow();
        var today = LocalDate(now, "America/Lima");
        var command = draft.Content.ToSubmission(today);
        var request = PurchaseRequest.CreateDraft(new(actor.UserId), command.RequiredDate, command.Priority,
            command.Items.Select(PurchaseRequestCommandService.BuildRequestedItem), null, now);
        request.Submit(today, now);
        await requests.AddAsync(request, ct);
        draft.RecordSubmission(request.Id.Value, now);
        await PersistSubmissionAsync(request, ct);
        return request.Id.Value;
    }

    public async Task<PurchaseRequestDraftView> GetRecurringAsync(Guid id, CancellationToken ct)
    {
        var request = await LoadRecurringAsync(id, ct);
        return RecurringView(request, await drafts.FindAsync(id, actor.UserId, ct));
    }

    public async Task<PurchaseRequestDraftView> CaptureRecurringAsync(Guid id, DraftContent content, long expectedVersion, CancellationToken ct)
    {
        var request = await LoadRecurringAsync(id, ct);
        RequestCollaborationService.CheckVersion(request.Version, expectedVersion);
        var now = clock.GetUtcNow();
        var draft = await drafts.FindAsync(id, actor.UserId, ct);
        request.MarkDraftEdited(now);
        if (draft is null)
        {
            draft = PurchaseRequestDraft.Create(actor.UserId, content, now, id);
            drafts.Add(draft);
        }
        else draft.Replace(content, now);
        await unitOfWork.CompleteAsync(ct);
        return RecurringView(request, draft);
    }

    public async Task EditCompleteRecurringAsync(Guid id, RegisterPurchaseRequestCommand command, long expectedVersion, CancellationToken ct)
    {
        var request = await LoadRecurringAsync(id, ct);
        RequestCollaborationService.CheckVersion(request.Version, expectedVersion);
        if (await drafts.FindAsync(id, actor.UserId, ct) is not null)
            throw new ConflictException("This occurrence has a partial capture. Retrieve and edit it using the draft capture endpoint.");
        request.UpdateDraft(command.RequiredDate, command.Priority,
            command.Items.Select(PurchaseRequestCommandService.BuildRequestedItem), clock.GetUtcNow());
        await unitOfWork.CompleteAsync(ct);
    }

    public async Task SubmitRecurringAsync(Guid id, long expectedVersion, CancellationToken ct)
    {
        var request = await LoadRecurringAsync(id, ct, allowSubmitted: true);
        if (request.Status != RequestStatus.Draft) return;
        RequestCollaborationService.CheckVersion(request.Version, expectedVersion);
        var schedule = await workflow.GetScheduleForOccurrenceAsync(request.ScheduleOccurrenceId!.Value, ct);
        var now = clock.GetUtcNow();
        var today = LocalDate(now, schedule?.TimeZoneId ?? "America/Lima");
        var draft = await drafts.FindAsync(id, actor.UserId, ct);
        var command = (draft?.Content ?? DraftContent.From(request)).ToSubmission(today);
        if (draft is not null)
        {
            request.UpdateDraft(command.RequiredDate, command.Priority,
                command.Items.Select(PurchaseRequestCommandService.BuildRequestedItem), now);
            // The submitted recurring record itself is the receipt and keeps its original ID.
            drafts.Remove(draft);
        }
        request.Submit(today, now);
        await PersistSubmissionAsync(request, ct);
    }

    private async Task<PurchaseRequestDraft> LoadManualAsync(Guid id, CancellationToken ct)
    {
        await RequireSpecialistAsync(ct);
        var draft = await drafts.FindAsync(id, actor.UserId, ct);
        return draft is { RecurringRequestId: null } ? draft : throw new NotFoundException("Draft was not found.");
    }

    private async Task<PurchaseRequest> LoadRecurringAsync(Guid id, CancellationToken ct, bool allowSubmitted = false)
    {
        await RequireSpecialistAsync(ct);
        var request = await requests.GetByIdAsync(new(id), ct);
        if (request is null || request.RequesterId.Value != actor.UserId || !request.ScheduleOccurrenceId.HasValue)
            throw new NotFoundException("Draft was not found.");
        if (!allowSubmitted && request.Status != RequestStatus.Draft) throw new ConflictException("The draft has already been submitted.");
        return request;
    }

    private async Task RequireSpecialistAsync(CancellationToken ct)
    {
        if (!actor.IsInRole(SmartQuoteRoles.ProductionSpecialist) ||
            !await users.IsActiveInRoleAsync(actor.UserId, SmartQuoteRoles.ProductionSpecialist, ct))
            throw new UnauthorizedAccessException("An active production specialist account is required.");
    }

    private async Task PersistSubmissionAsync(PurchaseRequest request, CancellationToken ct)
    {
        await unitOfWork.CompleteAsync(ct);
        await events.DispatchAsync(request.DomainEvents, ct);
        request.ClearDomainEvents();
    }

    private static DateOnly LocalDate(DateTimeOffset now, string zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, TimeZoneInfo.FindSystemTimeZoneById(zone)).DateTime);

    private static PurchaseRequestDraftView ManualView(PurchaseRequestDraft draft) =>
        new(draft.Id, draft.SubmittedRequestId, null, draft.SubmittedRequestId.HasValue ? "Submitted" : "Draft",
            draft.Version, draft.UpdatedAt, draft.Content);

    private static PurchaseRequestDraftView RecurringView(PurchaseRequest request, PurchaseRequestDraft? draft) =>
        new(request.Id.Value, request.Id.Value, request.ScheduleOccurrenceId, request.Status.ToString(),
            request.Version, request.UpdatedAt, draft?.Content ?? DraftContent.From(request));
}
