using SmartQuote.API.Shared.Domain;
using SmartQuote.API.SupplyRequests.Domain.Model.Aggregates;
using SmartQuote.API.SupplyRequests.Domain.Model.ValueObjects;
using Xunit;

namespace SmartQuote.Domain.Tests;

[Trait("Category", "Unit")]
public sealed class PurchaseRequestDraftTests
{
    private static readonly DateOnly Today = new(2026, 11, 30);
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    [Fact, Trait("Story", "US-TB02"), Trait("Scenario", "E2")]
    public void ARequiredTechnicalValueCanBeMissingWhileSavingButNotWhileSubmitting()
    {
        var partial = new DraftContent(Today.AddDays(1), "Normal",
            [new("Feed", 800m, "kg", [new("Protein", "GreaterThanOrEqual", null, "%", true)])]);
        var draft = PurchaseRequestDraft.Create(Guid.NewGuid(), partial, Now, Guid.NewGuid());
        var error = Assert.Throws<DraftValidationException>(() => draft.Content.ToSubmission(Today));
        Assert.Contains("items[0].requirements[0].expectedValue", error.Errors.Keys);
        Assert.Equal(1, draft.Version);
        Assert.Null(draft.SubmittedRequestId);
    }

    [Fact, Trait("Story", "US-TB09"), Trait("Scenario", "E1")]
    public void AnEmptyManualDraftCanBeSavedButAnInvalidPresentQuantityIsRejected()
    {
        var draft = PurchaseRequestDraft.Create(Guid.NewGuid(), new(null, null, null), Now);
        var error = Assert.Throws<DraftValidationException>(() =>
            draft.Replace(new(null, null, [new(null, 0, null, null)]), Now.AddMinutes(1)));
        Assert.Contains("items[0].quantity", error.Errors.Keys);
        Assert.Equal(1, draft.Version);
        Assert.Null(draft.Content.Items);
    }

    [Fact, Trait("Story", "US-TB09"), Trait("Scenario", "E2")]
    public void ASubmittedDraftRetainsItsReceiptAndCannotBeEdited()
    {
        var content = new DraftContent(Today, "Normal",
            [new("Feed", 800m, "kg", [new("Protein", "GreaterThanOrEqual", "21", "%", true)])]);
        var draft = PurchaseRequestDraft.Create(Guid.NewGuid(), content, Now);
        Assert.Equal(Today, draft.Content.ToSubmission(Today).RequiredDate);
        var request = Guid.NewGuid();
        draft.RecordSubmission(request, Now);
        Assert.Throws<ConflictException>(() => draft.Replace(content, Now));
        Assert.Throws<ConflictException>(() => draft.RecordSubmission(Guid.NewGuid(), Now));
        Assert.Equal(request, draft.SubmittedRequestId);
    }
}
