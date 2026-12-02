using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartQuote.API.Shared.Application.Security;
using SmartQuote.API.SupplyRequests.Application;
using SmartQuote.API.SupplyRequests.Domain.Model.Aggregates;
using SmartQuote.API.SupplyRequests.Domain.Model.Entities;
using SmartQuote.API.SupplyRequests.Domain.Model.Enums;
using SmartQuote.API.SupplyRequests.Interfaces.REST.Transform;

namespace SmartQuote.API.SupplyRequests.Interfaces.REST;

public sealed record ProposeRequirementResource(string? Operator, string? ExpectedValue, string? UnitOfMeasure,
    string Reason, long ExpectedClarificationVersion, long ExpectedRequestVersion);
public sealed record DecideRequirementProposalResource(string Decision, string Reason, long ExpectedVersion);
public sealed record RequirementProposalResource(Guid Id, Guid ClarificationId, Guid RequestId, Guid ItemId,
    Guid RequirementId, long BaseTechnicalRevision, RequirementDefinition Previous, RequirementDefinition Proposed,
    Guid ProposedBy, string Reason, DateTimeOffset ProposedAt, string Status, Guid? DecidedBy,
    string? DecisionReason, DateTimeOffset? DecidedAt, long? AppliedTechnicalRevision, long Version)
{
    internal static RequirementProposalResource From(RequirementProposal proposal) =>
        new(proposal.Id, proposal.ClarificationId, proposal.RequestId.Value, proposal.ItemId, proposal.RequirementId,
            proposal.BaseTechnicalRevision, proposal.Previous, proposal.Proposed, proposal.ProposedBy, proposal.Reason,
            proposal.ProposedAt, proposal.Status.ToString(), proposal.DecidedBy, proposal.DecisionReason,
            proposal.DecidedAt, proposal.AppliedTechnicalRevision, proposal.Version);
}

[ApiController, Authorize]
[Route("api/v1/technical-clarifications/{clarificationId:guid}/requirement-proposals")]
[ProducesResponseType(typeof(ProblemDetails), 400)]
[ProducesResponseType(typeof(ProblemDetails), 401)]
[ProducesResponseType(typeof(ProblemDetails), 403)]
[ProducesResponseType(typeof(ProblemDetails), 404)]
[ProducesResponseType(typeof(ProblemDetails), 409)]
[ProducesResponseType(typeof(ProblemDetails), 422)]
public sealed class RequirementProposalsController(RequirementProposalService service) : ControllerBase
{
    [HttpPost, Authorize(Roles = SmartQuoteRoles.ProductionSpecialist)]
    [ProducesResponseType<RequirementProposalResource>(201)]
    public async Task<ActionResult<RequirementProposalResource>> Create(Guid clarificationId, ProposeRequirementResource resource, CancellationToken ct)
    {
        var op = resource.Operator is null ? (ComparisonOperator?)null : EnumResourceParser.Parse<ComparisonOperator>(resource.Operator, "operator");
        var proposal = await service.ProposeAsync(clarificationId, new(op, resource.ExpectedValue, resource.UnitOfMeasure,
            resource.Reason, resource.ExpectedClarificationVersion, resource.ExpectedRequestVersion), ct);
        return CreatedAtAction(nameof(List), new { clarificationId }, RequirementProposalResource.From(proposal));
    }

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<RequirementProposalResource>), 200)]
    public async Task<ActionResult<IReadOnlyList<RequirementProposalResource>>> List(Guid clarificationId,
        int page = 1, int pageSize = 20, CancellationToken ct = default) =>
        Ok((await service.ListAsync(clarificationId, page, pageSize, ct)).Select(RequirementProposalResource.From).ToArray());

    [HttpPost("{proposalId:guid}/decision"), Authorize(Roles = SmartQuoteRoles.PurchaseManager)]
    [ProducesResponseType<RequirementProposalResource>(200)]
    public async Task<ActionResult<RequirementProposalResource>> Decide(Guid clarificationId, Guid proposalId,
        DecideRequirementProposalResource resource, CancellationToken ct)
    {
        var accept = resource.Decision.ToLowerInvariant() switch
        {
            "accept" => true,
            "reject" => false,
            _ => throw new ArgumentException("Decision must be Accept or Reject.")
        };
        return Ok(RequirementProposalResource.From(await service.DecideAsync(clarificationId, proposalId,
            accept, resource.Reason, resource.ExpectedVersion, ct)));
    }
}
