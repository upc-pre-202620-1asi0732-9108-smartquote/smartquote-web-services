using System.Net;
using System.Text.Json;
using Reqnroll;
using Xunit;

namespace SmartQuote.Bdd.Tests.Steps;

public sealed partial class PurchaseFlowSteps
{
    private Guid _previewScenario;
    private Guid _pinnedItem;
    private Guid _pinnedQuote;
    private JsonElement _distributionPreview;
    private Guid _issuedOrder;
    private JsonElement _approvalOutcome;

    [Given("a distributed scenario with a second eligible offer for one item")]
    public Task GivenEligiblePin() => PreparePinAsync(isEligible: true);

    [Given("a distributed scenario with a noncompliant offer for one item")]
    public Task GivenIneligiblePin() => PreparePinAsync(isEligible: false);

    private async Task PreparePinAsync(bool isEligible)
    {
        const string role = "PurchaseAnalyst";
        var input = new
        {
            requiredDate = DateTime.UtcNow.AddDays(7).ToString("yyyy-MM-dd"),
            priority = "Normal",
            items = new[] { "Growth feed", "Starter feed" }.Select(description => new
            {
                description, quantity = 1, unitOfMeasure = "unit",
                requirements = new[] { new
                {
                    name = "documentReference", @operator = "Contains", expectedValue = "a",
                    unitOfMeasure = "", isMandatory = true
                } }
            }).ToArray()
        };
        var request = await SendJsonAsync(HttpMethod.Post, "/api/v1/purchase-requests", input, "ProductionSpecialist");
        Assert.Equal(HttpStatusCode.Created, request.Status);
        var requestId = request.Body.GetProperty("requestId").GetGuid();
        var path = $"/api/v1/purchase-requests/{requestId}";
        var version = request.Body.GetProperty("version").GetInt64();
        async Task Advance(string status)
        {
            var changed = await SendJsonAsync(HttpMethod.Put, path + "/status",
                new { nextStatus = status, expectedVersion = version, reason = "Distributed preview test" }, role);
            Assert.Equal(HttpStatusCode.NoContent, changed.Status);
            version = (await SendAsync(HttpMethod.Get, path, role)).Body.GetProperty("version").GetInt64();
        }

        await Advance("UnderReview");
        await Advance("QuotationCollection");
        var items = request.Body.GetProperty("items").EnumerateArray().ToArray();
        _pinnedItem = items[0].GetProperty("itemId").GetGuid();
        var firstQuote = await UploadAndVerifyHistoryQuote(path, _pinnedItem);
        var alternative = await UploadAndVerifyHistoryQuote(path, _pinnedItem, isEligible);
        _pinnedQuote = isEligible
            ? new[] { firstQuote, alternative }.OrderBy(g => g.ToString(), StringComparer.Ordinal).Last()
            : alternative;
        await UploadAndVerifyHistoryQuote(path, items[1].GetProperty("itemId").GetGuid());

        var criteria = new List<object>();
        foreach (var item in items)
        {
            criteria.Add(new
            {
                name = "Document " + criteria.Count, targetField = item.GetProperty("requirements")[0].GetProperty("requirementId").GetString(),
                category = "TechnicalCompliance", mode = "Mandatory", @operator = "Contains", expectedValue = "a",
                unitOfMeasure = "", weight = 0, displayOrder = criteria.Count + 1
            });
        }
        criteria.Add(new
        {
            name = "Price", targetField = "totalPrice", category = "Price", mode = "Weighted",
            @operator = "LessThanOrEqual", expectedValue = "999999", unitOfMeasure = "PEN", weight = 100, displayOrder = 3
        });
        var scenario = await SendJsonAsync(HttpMethod.Post, "/api/v1/evaluation-scenarios", new { requestId, criteria }, role);
        Assert.Equal(HttpStatusCode.Created, scenario.Status);
        _previewScenario = scenario.Body.GetProperty("scenarioId").GetGuid();
        await Advance("Evaluation");
    }

    [When("the analyst previews the distribution with that offer pinned")]
    public async Task WhenAnalystPinsOffer()
    {
        var result = await SendJsonAsync(HttpMethod.Post, $"/api/v1/evaluation-scenarios/{_previewScenario}/distributed-simulations/preview",
            new { requestedItemId = _pinnedItem, quotationId = _pinnedQuote }, "PurchaseAnalyst");
        Assert.Equal(HttpStatusCode.OK, result.Status);
        _distributionPreview = result.Body;
    }

    [Then("the variant keeps the pinned offer and reports the difference from the automatic total")]
    public void ThenPinnedOfferAppearsInVariant()
    {
        Assert.True(_distributionPreview.GetProperty("canUseVariant").GetBoolean(), _distributionPreview.GetRawText());
        var baseline = _distributionPreview.GetProperty("baseline");
        var variant = _distributionPreview.GetProperty("variant");
        Guid Offer(JsonElement combination, bool isPinned) => combination.GetProperty("allocations").EnumerateArray()
            .Single(entry => (entry.GetProperty("requestedItemId").GetGuid() == _pinnedItem) == isPinned)
            .GetProperty("quotationId").GetGuid();
        Assert.NotEqual(_pinnedQuote, Offer(baseline, isPinned: true));
        Assert.Equal(_pinnedQuote, Offer(variant, isPinned: true));
        Assert.Equal(Offer(baseline, isPinned: false), Offer(variant, isPinned: false));
        Assert.Equal(variant.GetProperty("totalPen").GetDecimal() - baseline.GetProperty("totalPen").GetDecimal(),
            _distributionPreview.GetProperty("differencePen").GetDecimal());
    }

    [Then("the variant is rejected and the response identifies the affected item")]
    public void ThenPinIsRejected()
    {
        Assert.False(_distributionPreview.GetProperty("canUseVariant").GetBoolean());
        Assert.True(_distributionPreview.GetProperty("baseline").GetProperty("isComplete").GetBoolean(), _distributionPreview.GetRawText());
        Assert.Equal(JsonValueKind.Null, _distributionPreview.GetProperty("variant").ValueKind);
        Assert.Contains(_distributionPreview.GetProperty("issues").EnumerateArray(), issue =>
            issue.GetProperty("code").GetString() == "PIN_INELIGIBLE" &&
            issue.GetProperty("requestedItemId").GetGuid() == _pinnedItem);
    }

    [Given("the current simulation issued an order before the manager disconnected")]
    public async Task GivenOrderIssued()
    {
        var simulation = await SendAsync(HttpMethod.Get, $"/api/v1/simulations/{_historyTarget}", "PurchaseManager");
        Assert.Equal(HttpStatusCode.OK, simulation.Status);
        var recommendation = simulation.Body.GetProperty("recommendation");
        Assert.True(recommendation.ValueKind == JsonValueKind.Object, simulation.Body.GetRawText());
        var quoteId = recommendation.GetProperty("quotationId").GetGuid();
        var approval = await SendJsonAsync(HttpMethod.Post, $"/api/v1/simulations/{_historyTarget}/quotations/{quoteId}/purchase-orders",
            new { deliveryConditions = "Morning delivery", deliveryDestination = "Test facility" }, "PurchaseManager");
        Assert.Equal(HttpStatusCode.Created, approval.Status);
        _issuedOrder = approval.Body.GetProperty("purchaseOrderId").GetGuid();
        _tokens.Remove("PurchaseManager");
    }

    [When("a manager in a new session checks the current decision")]
    public Task WhenCheckingIssuedDecision() => ReadApprovalOutcome(_historyTarget);

    [When("a manager in a new session checks the previous decision")]
    public Task WhenCheckingPreviousDecision() => ReadApprovalOutcome(_historyOrigin);

    private async Task ReadApprovalOutcome(Guid runId)
    {
        var result = await SendAsync(HttpMethod.Get, $"/api/v1/simulations/{runId}/approval-outcome", "PurchaseManager");
        Assert.Equal(HttpStatusCode.OK, result.Status);
        _approvalOutcome = result.Body;
    }

    [Then("the outcome contains the previously issued order")]
    public void ThenPreviouslyIssuedOrderIsRecovered()
    {
        Assert.Equal("Issued", _approvalOutcome.GetProperty("status").GetString());
        var order = Assert.Single(_approvalOutcome.GetProperty("orders").EnumerateArray());
        Assert.Equal(_issuedOrder, order.GetProperty("purchaseOrderId").GetGuid());
    }

    [Then("the outcome is unconfirmed and contains no orders")]
    public void ThenTheOutcomeIsUnconfirmed()
    {
        Assert.Equal("NotConfirmed", _approvalOutcome.GetProperty("status").GetString());
        Assert.Empty(_approvalOutcome.GetProperty("orders").EnumerateArray());
    }
}
