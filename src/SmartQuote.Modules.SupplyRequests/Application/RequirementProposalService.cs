using SmartQuote.API.Shared.Application.Security;
using SmartQuote.API.Shared.Domain;
using SmartQuote.API.Shared.Domain.Model.ValueObjects;
using SmartQuote.API.SupplyRequests.Application.Ports;
using SmartQuote.API.SupplyRequests.Domain.Model.Aggregates;
using SmartQuote.API.SupplyRequests.Domain.Model.Entities;
using SmartQuote.API.SupplyRequests.Domain.Model.Enums;
using SmartQuote.API.SupplyRequests.Domain.Model.ValueObjects;

namespace SmartQuote.API.SupplyRequests.Application;

public sealed record ProposeRequirementChange(ComparisonOperator? Operator, string? ExpectedValue, string? UnitOfMeasure,
    string Reason, long ExpectedClarificationVersion, long ExpectedRequestVersion);

public sealed class RequirementProposalService(ISupplyWorkflowStore store, IPurchaseRequestRepository requests,
    ISupplyRequestsUnitOfWork unitOfWork, IRequestUserDirectory users, ICurrentUser actor, TimeProvider clock,
    IDomainEventDispatcher events)
{
    public async Task<RequirementProposal> ProposeAsync(Guid clarificationId, ProposeRequirementChange command, CancellationToken ct)
    {
        await RequireActiveRoleAsync(SmartQuoteRoles.ProductionSpecialist, ct);
        var clarification = await FindClarificationAsync(clarificationId, ct);
        if (clarification.SpecialistId != actor.UserId) throw new UnauthorizedAccessException();
        var request = await FindRequestAsync(clarification.RequestId, ct);
        if (!request.IsActive) throw new DomainException("The request is not active.");
        RequestCollaborationService.CheckVersion(clarification.Version, command.ExpectedClarificationVersion);
        RequestCollaborationService.CheckVersion(request.Version, command.ExpectedRequestVersion);
        if (await store.HasPendingProposalAsync(request.Id, clarification.ItemId, clarification.RequirementId, ct))
            throw new ConflictException("A proposal for this requirement is already pending.", "proposal_already_pending");

        var current = request.Items.SingleOrDefault(i => i.Id.Value == clarification.ItemId)?
            .Requirements.SingleOrDefault(r => r.Id.Value == clarification.RequirementId)
            ?? throw new NotFoundException("The clarification requirement was not found.");
        var replacement = TechnicalRequirement.Create(current.Name, command.Operator ?? current.Operator,
            command.ExpectedValue ?? current.ExpectedValue, command.UnitOfMeasure ?? current.UnitOfMeasure, current.IsMandatory);
        if (replacement.ExpectedValue.Length > 250 || replacement.UnitOfMeasure.Length > 30)
            throw new DomainException("Expected value and unit of measure cannot exceed 250 and 30 characters respectively.");

        var proposal = RequirementProposal.Create(clarification, request.TechnicalRevision, RequirementDefinition.From(current),
            RequirementDefinition.From(replacement), actor.UserId, command.Reason, clock.GetUtcNow());
        store.AddProposal(proposal);
        await unitOfWork.CompleteAsync(ct);
        return proposal;
    }

    public async Task<RequirementProposal> DecideAsync(Guid clarificationId, Guid proposalId, bool accept,
        string reason, long expectedVersion, CancellationToken ct)
    {
        await RequireActiveRoleAsync(SmartQuoteRoles.PurchaseManager, ct);
        var proposal = await store.GetProposalAsync(clarificationId, proposalId, ct)
            ?? throw new NotFoundException("Requirement proposal was not found.");
        RequestCollaborationService.CheckVersion(proposal.Version, expectedVersion);
        var request = await FindRequestAsync(proposal.RequestId, ct);
        var now = clock.GetUtcNow();
        proposal.Decide(accept, request.TechnicalRevision, actor.UserId, reason, now);
        if (accept)
        {
            var clarification = await FindClarificationAsync(clarificationId, ct);
            var p = proposal.Proposed;
            var replacement = TechnicalRequirement.Create(p.Name, Enum.Parse<ComparisonOperator>(p.Operator),
                p.ExpectedValue, p.UnitOfMeasure, p.IsMandatory);
            request.ReviseRequirement(clarification.Id, proposal.ItemId, proposal.RequirementId, replacement,
                actor.UserId, proposal.DecisionReason!, now);
            clarification.MarkRevisionApplied();
        }
        // EF commits the decision, the revision and the clarification together. The request version protects
        // the write when a different decision or an order changes the same request concurrently.
        await unitOfWork.CompleteAsync(ct);
        if (accept)
        {
            await events.DispatchAsync(request.DomainEvents, ct);
            request.ClearDomainEvents();
        }
        return proposal;
    }

    public async Task<IReadOnlyList<RequirementProposal>> ListAsync(Guid clarificationId, int page, int pageSize, CancellationToken ct)
    {
        var clarification = await FindClarificationAsync(clarificationId, ct);
        if (actor.IsInRole(SmartQuoteRoles.PurchaseManager))
            await RequireActiveRoleAsync(SmartQuoteRoles.PurchaseManager, ct);
        else if (actor.IsInRole(SmartQuoteRoles.PurchaseAnalyst))
            await RequireActiveRoleAsync(SmartQuoteRoles.PurchaseAnalyst, ct);
        else
        {
            await RequireActiveRoleAsync(SmartQuoteRoles.ProductionSpecialist, ct);
            if (clarification.SpecialistId != actor.UserId) throw new NotFoundException("Clarification was not found.");
        }
        if (page < 1 || pageSize is < 1 or > 100 || page > int.MaxValue / pageSize)
            throw new ArgumentException("Invalid proposal pagination.");
        return await store.ListProposalsAsync(clarificationId, (page - 1) * pageSize, pageSize, ct);
    }

    private async Task RequireActiveRoleAsync(string role, CancellationToken ct)
    {
        if (!actor.IsInRole(role) || !await users.IsActiveInRoleAsync(actor.UserId, role, ct))
            throw new UnauthorizedAccessException("An active account with the required role is needed.");
    }

    private async Task<TechnicalClarification> FindClarificationAsync(Guid id, CancellationToken ct) =>
        await store.GetClarificationAsync(id, ct) ?? throw new NotFoundException("Clarification was not found.");

    private async Task<PurchaseRequest> FindRequestAsync(PurchaseRequestId id, CancellationToken ct) =>
        await requests.GetByIdAsync(id, ct) ?? throw new NotFoundException("Purchase request was not found.");
}
