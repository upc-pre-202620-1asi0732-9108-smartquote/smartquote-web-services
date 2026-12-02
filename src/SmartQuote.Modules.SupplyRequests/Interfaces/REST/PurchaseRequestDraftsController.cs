using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartQuote.API.Shared.Application.Security;
using SmartQuote.API.SupplyRequests.Application;
using SmartQuote.API.SupplyRequests.Domain.Model.ValueObjects;
using SmartQuote.API.SupplyRequests.Interfaces.REST.Resources;
using SmartQuote.API.SupplyRequests.Interfaces.REST.Transform;

namespace SmartQuote.API.SupplyRequests.Interfaces.REST;

[ApiController, Authorize(Roles = SmartQuoteRoles.ProductionSpecialist), DraftValidationFilter]
[Route("api/v1/purchase-request-drafts")]
[ProducesResponseType(typeof(ProblemDetails), 400)]
[ProducesResponseType(typeof(ProblemDetails), 401)]
[ProducesResponseType(typeof(ProblemDetails), 403)]
[ProducesResponseType(typeof(ProblemDetails), 404)]
[ProducesResponseType(typeof(ProblemDetails), 409)]
[ProducesResponseType(typeof(ValidationProblemDetails), 422)]
public sealed class PurchaseRequestDraftsController(PurchaseRequestDraftService drafts, PurchaseRequestQueryService queries) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<PurchaseRequestDraftView>(201)]
    public async Task<ActionResult<PurchaseRequestDraftView>> Create(DraftContent content, CancellationToken ct)
    {
        var draft = await drafts.CreateAsync(content, ct);
        return CreatedAtAction(nameof(Get), new { draftId = draft.DraftId }, draft);
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<PurchaseRequestDraftView>>> List(int page = 1, int pageSize = 20, CancellationToken ct = default) =>
        Ok(await drafts.ListAsync(page, pageSize, ct));

    [HttpGet("{draftId:guid}")]
    public async Task<ActionResult<PurchaseRequestDraftView>> Get(Guid draftId, CancellationToken ct) =>
        Ok(await drafts.GetAsync(draftId, ct));

    [HttpPut("{draftId:guid}")]
    public async Task<ActionResult<PurchaseRequestDraftView>> Edit(Guid draftId, EditPurchaseRequestDraftResource resource, CancellationToken ct) =>
        Ok(await drafts.EditAsync(draftId, resource.Content, resource.ExpectedVersion, ct));

    [HttpPost("{draftId:guid}/submit")]
    public async Task<ActionResult<PurchaseRequestResource>> Submit(Guid draftId, ExpectedVersionResource resource, CancellationToken ct)
    {
        var requestId = await drafts.SubmitAsync(draftId, resource.ExpectedVersion, ct);
        return Ok(PurchaseRequestResourceFromViewAssembler.ToResource(await queries.GetByIdAsync(requestId, ct)));
    }
}
