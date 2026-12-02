using SmartQuote.API.Shared.Domain;
using SmartQuote.API.SupplyRequests.Domain.Model.Aggregates;
using SmartQuote.API.SupplyRequests.Domain.Model.Entities;
using Xunit;

namespace SmartQuote.Domain.Tests;

[Trait("Category", "Unit")]
public sealed class RequirementProposalTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
    private static readonly RequirementDefinition Current = new("Protein", "GreaterThanOrEqual", "20", "%", true);

    private static TechnicalClarification OpenClarification(Guid specialist) =>
        TechnicalClarification.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), specialist, "Confirm the specification.", 3, Now);

    [Fact, Trait("Story", "US-TB01"), Trait("Scenario", "E1")]
    public void ProposalRequiresTheRecipientAndAnActualChange()
    {
        var specialist = Guid.NewGuid();
        var clarification = OpenClarification(specialist);
        Assert.Throws<UnauthorizedAccessException>(() =>
            RequirementProposal.Create(clarification, 3, Current, Current with { ExpectedValue = "21" }, Guid.NewGuid(), "Updated", Now));
        Assert.Throws<DomainException>(() =>
            RequirementProposal.Create(clarification, 3, Current, Current, specialist, "Unchanged", Now));
        Assert.Equal("Pending", clarification.Status);
    }

    [Fact, Trait("Story", "US-TB01"), Trait("Scenario", "E3")]
    public void AStaleProposalCannotBeAcceptedButCanBeRejected()
    {
        var specialist = Guid.NewGuid();
        var manager = Guid.NewGuid();
        var proposal = RequirementProposal.Create(OpenClarification(specialist), 3, Current,
            Current with { ExpectedValue = "21" }, specialist, "Technical correction", Now);
        var conflict = Assert.Throws<ConflictException>(() => proposal.Decide(true, 4, manager, "Accept", Now));
        Assert.Equal("technical_proposal_outdated", conflict.Code);
        Assert.Equal(3L, conflict.Details!["baseTechnicalRevision"]);
        Assert.Equal(4L, conflict.Details["currentTechnicalRevision"]);
        Assert.Equal(RequirementProposalStatus.Pending, proposal.Status);
        proposal.Decide(false, 4, manager, "Propose again with the current baseline", Now);
        Assert.Equal(RequirementProposalStatus.Rejected, proposal.Status);
        Assert.Equal(manager, proposal.DecidedBy);
        Assert.Null(proposal.AppliedTechnicalRevision);
        Assert.Throws<ConflictException>(() => proposal.Decide(false, 4, manager, "Repeated decision", Now));
    }
}
