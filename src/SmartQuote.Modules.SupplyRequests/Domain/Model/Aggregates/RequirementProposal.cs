using SmartQuote.API.Shared.Domain;
using SmartQuote.API.SupplyRequests.Domain.Model.Entities;
using SmartQuote.API.SupplyRequests.Domain.Model.ValueObjects;

namespace SmartQuote.API.SupplyRequests.Domain.Model.Aggregates;

public enum RequirementProposalStatus { Pending, Accepted, Rejected }

public sealed class RequirementProposal
{
    public Guid Id { get; private set; }
    public Guid ClarificationId { get; private set; }
    public PurchaseRequestId RequestId { get; private set; } = null!;
    public Guid ItemId { get; private set; }
    public Guid RequirementId { get; private set; }
    public long BaseTechnicalRevision { get; private set; }
    public RequirementDefinition Previous { get; private set; } = null!;
    public RequirementDefinition Proposed { get; private set; } = null!;
    public Guid ProposedBy { get; private set; }
    public string Reason { get; private set; } = null!;
    public DateTimeOffset ProposedAt { get; private set; }
    public RequirementProposalStatus Status { get; private set; }
    public Guid? DecidedBy { get; private set; }
    public string? DecisionReason { get; private set; }
    public DateTimeOffset? DecidedAt { get; private set; }
    public long? AppliedTechnicalRevision { get; private set; }
    public long Version { get; private set; }

    private RequirementProposal() { }

    public static RequirementProposal Create(TechnicalClarification clarification, long baseRevision,
        RequirementDefinition previous, RequirementDefinition proposed, Guid actor, string reason, DateTimeOffset now)
    {
        if (clarification.Status is not ("Pending" or "Answered"))
            throw new DomainException("Only an open clarification can receive a proposal.");
        if (actor != clarification.SpecialistId) throw new UnauthorizedAccessException();
        if (previous == proposed) throw new DomainException("The proposed specification must differ from the current one.");
        return new()
        {
            Id = Guid.NewGuid(), ClarificationId = clarification.Id, RequestId = clarification.RequestId,
            ItemId = clarification.ItemId, RequirementId = clarification.RequirementId, BaseTechnicalRevision = baseRevision,
            Previous = previous, Proposed = proposed, ProposedBy = actor, Reason = ValidateReason(reason), ProposedAt = now,
            Status = RequirementProposalStatus.Pending, Version = 1
        };
    }

    public void EnsureCanDecide(long currentRevision, bool accept)
    {
        if (Status != RequirementProposalStatus.Pending)
            throw new ConflictException("The proposal already has a decision.", "proposal_already_decided");
        if (accept && currentRevision != BaseTechnicalRevision)
            throw new ConflictException("The technical specification changed. Review the current revision before proposing again.",
                "technical_proposal_outdated", new Dictionary<string, object?>
                {
                    ["baseTechnicalRevision"] = BaseTechnicalRevision, ["currentTechnicalRevision"] = currentRevision
                });
    }

    public void Decide(bool accept, long currentRevision, Guid actor, string reason, DateTimeOffset now)
    {
        EnsureCanDecide(currentRevision, accept);
        DecisionReason = ValidateReason(reason);
        Status = accept ? RequirementProposalStatus.Accepted : RequirementProposalStatus.Rejected;
        DecidedBy = actor;
        DecidedAt = now;
        AppliedTechnicalRevision = accept ? currentRevision + 1 : null;
        Version++;
    }

    private static string ValidateReason(string reason)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 2000)
            throw new DomainException("A reason of 1–2000 characters is required.");
        return reason.Trim();
    }
}
