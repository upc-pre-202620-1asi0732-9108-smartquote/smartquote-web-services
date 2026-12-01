using SmartQuote.API.SupplyRequests.Domain.Model.ValueObjects;

namespace SmartQuote.API.SupplyRequests.Interfaces.REST.Resources;

public sealed record EditPurchaseRequestDraftResource(long ExpectedVersion, DraftContent Content);
