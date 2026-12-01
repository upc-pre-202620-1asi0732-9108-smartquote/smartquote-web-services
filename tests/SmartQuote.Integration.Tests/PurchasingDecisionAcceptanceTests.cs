using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SmartQuote.API.PurchaseOrdering.Infrastructure.Persistence.EFC.Configuration;
using Xunit;

namespace SmartQuote.Integration.Tests;

[Trait("Category", "Integration")]
public sealed class PurchasingDecisionAcceptanceTests
{
    // US-TB04 E1: three offers, a different winner for one item, and one exchange-rate lookup for both combinations.
    [Fact, Trait("Story", "US-TB04"), Trait("Scenario", "E1")]
    public async Task PreviewPinsOneItemAndLeavesOfficialRunHistoryIntact()
    {
        using var flow = new StoryFlow();
        var official = await AdvancedPurchasingAcceptanceTests.Distributed(flow, usd: true);
        await flow.Quote("multi-third.pdf");
        var items = flow.Request.GetProperty("items");
        var firstItem = items[0].GetProperty("itemId").GetGuid();
        var pin = official.GetProperty("distribution").GetProperty("allocations").EnumerateArray()
            .Single(a => a.GetProperty("requestedItemId").GetGuid() != firstItem).GetProperty("quotationId").GetGuid();
        var historyPath = $"/api/v1/purchase-requests/{flow.RequestId}/simulations";
        var history = await StoryFlow.Json(await flow.Analyst.GetAsync(historyPath));
        var priorRateCalls = flow.Factory.ExchangeRate.Calls;

        var result = await StoryFlow.Json(await flow.Analyst.PostAsJsonAsync(PreviewPath(official),
            new { requestedItemId = firstItem, quotationId = pin }));

        Assert.Equal(priorRateCalls + 1, flow.Factory.ExchangeRate.Calls);
        Assert.StartsWith("SUNAT", result.GetProperty("exchangeRate").GetProperty("source").GetString());
        Assert.True(result.GetProperty("canUseVariant").GetBoolean());
        Assert.False(result.TryGetProperty("simulationRunId", out _));
        Assert.Equal(3, result.GetProperty("candidates").EnumerateArray().Count(c => c.GetProperty("itemId").GetGuid() == firstItem));
        var baseline = result.GetProperty("baseline");
        var variant = result.GetProperty("variant");
        Assert.Equal(500m, baseline.GetProperty("totalPen").GetDecimal());
        Assert.Equal(700m, variant.GetProperty("totalPen").GetDecimal());
        Assert.Equal(200m, result.GetProperty("differencePen").GetDecimal());
        JsonElement Allocation(JsonElement combination, bool isPinned) => combination.GetProperty("allocations").EnumerateArray()
            .Single(a => (a.GetProperty("requestedItemId").GetGuid() == firstItem) == isPinned);
        Assert.Equal(pin, Allocation(variant, isPinned: true).GetProperty("quotationId").GetGuid());
        UserStoryAcceptanceTests.AssertEquivalentJson(Allocation(baseline, isPinned: false), Allocation(variant, isPinned: false));
        var after = await StoryFlow.Json(await flow.Analyst.GetAsync(historyPath));
        UserStoryAcceptanceTests.AssertEquivalentJson(history, after);
    }

    // US-TB04 E2: insufficient quantity or a failed mandatory requirement identifies the affected item.
    [Theory, Trait("Story", "US-TB04"), Trait("Scenario", "E2")]
    [InlineData("multi-third-short.pdf", "cantidad ofertada")]
    [InlineData("multi-third-noncompliant.pdf", "Proteína")]
    public async Task PreviewRejectsAnIneligiblePinAndExplainsWhy(string file, string reason)
    {
        using var flow = new StoryFlow();
        var official = await AdvancedPurchasingAcceptanceTests.Distributed(flow);
        var quote = await flow.Quote(file);
        var quotationId = quote.GetProperty("quotationId").GetGuid();
        var requestedItemId = flow.Request.GetProperty("items")[1].GetProperty("itemId").GetGuid();
        var path = PreviewPath(official);

        var result = await StoryFlow.Json(await flow.Analyst.PostAsJsonAsync(path, new { requestedItemId, quotationId }));
        Assert.False(result.GetProperty("canUseVariant").GetBoolean());
        Assert.True(result.GetProperty("baseline").GetProperty("isComplete").GetBoolean());
        Assert.Equal(JsonValueKind.Null, result.GetProperty("variant").ValueKind);
        Assert.Equal(JsonValueKind.Null, result.GetProperty("differencePen").ValueKind);
        Assert.Contains(result.GetProperty("issues").EnumerateArray(), issue =>
            issue.GetProperty("code").GetString() == "PIN_INELIGIBLE" &&
            issue.GetProperty("requestedItemId").GetGuid() == requestedItemId &&
            issue.GetProperty("message").GetString()!.Contains(reason, StringComparison.OrdinalIgnoreCase));

        using var foreign = await flow.Analyst.PostAsJsonAsync(path, new { requestedItemId, quotationId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        using var empty = await flow.Analyst.PostAsJsonAsync(path, new { requestedItemId = Guid.Empty, quotationId });
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        using var specialist = await flow.Production.PostAsJsonAsync(path, new { requestedItemId, quotationId });
        Assert.Equal(HttpStatusCode.Forbidden, specialist.StatusCode);
    }

    // US-TB10 E1: a new authorized session recovers the exact previously committed orders.
    [Theory, Trait("Story", "US-TB10"), Trait("Scenario", "E1")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LostApprovalResponseIsRecoveredWithoutIssuingAnything(bool distributed)
    {
        using var flow = new StoryFlow();
        var run = distributed
            ? await AdvancedPurchasingAcceptanceTests.Distributed(flow, usd: true)
            : (await flow.Ready()).Run;
        var runId = run.GetProperty("simulationRunId").GetGuid();
        using (var approval = distributed ? await AdvancedPurchasingAcceptanceTests.Award(flow, run, Guid.NewGuid().ToString()) : await flow.Approve(run))
        {
            Assert.Equal(HttpStatusCode.Created, approval.StatusCode);
            // Leave the response unread, as it would be after an interrupted client connection.
        }

        var existing = await StoryFlow.Json(await flow.Manager.GetAsync($"/api/v1/purchase-requests/{flow.RequestId}/purchase-award"));
        var fxCalls = flow.Factory.ExchangeRate.Calls;
        using var renewedSession = flow.Client("PurchaseManager", Guid.NewGuid());
        var path = OutcomePath(runId);
        var result = await StoryFlow.Json(await renewedSession.GetAsync(path));
        Assert.Equal("Issued", result.GetProperty("status").GetString());
        Assert.Equal(distributed ? "DistributedByItem" : "SingleSupplier", result.GetProperty("mode").GetString());
        Assert.Equal(runId, result.GetProperty("simulationRunId").GetGuid());
        Assert.Equal(flow.RequestId, result.GetProperty("requestId").GetGuid());
        Assert.Equal(existing.GetProperty("award").GetProperty("id").GetGuid(), result.GetProperty("award").GetProperty("id").GetGuid());
        Assert.False(result.GetProperty("award").TryGetProperty("idempotencyKey", out _));
        Assert.False(result.GetProperty("award").TryGetProperty("requestHash", out _));
        Assert.Equal(distributed ? 2 : 1, result.GetProperty("orders").GetArrayLength());
        UserStoryAcceptanceTests.AssertEquivalentJson(existing.GetProperty("orders"), result.GetProperty("orders"));
        UserStoryAcceptanceTests.AssertEquivalentJson(result, await StoryFlow.Json(await renewedSession.GetAsync(path)));
        Assert.Equal(fxCalls, flow.Factory.ExchangeRate.Calls);

        using var scope = flow.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PurchaseOrderingDbContext>();
        Assert.Equal(1, await db.PurchaseAwards.CountAsync(a => a.SimulationRunId == runId));
        Assert.Equal(distributed ? 2 : 1, await db.PurchaseOrders.CountAsync(o => o.SourceDecision.SimulationRunId == runId.ToString()));
    }

    // US-TB10 E2: confirmation is scoped to the exact run and reading it cannot bypass approval guards.
    [Fact, Trait("Story", "US-TB10"), Trait("Scenario", "E2")]
    public async Task UnconfirmedOutcomeDoesNotInheritAnotherRunOrBypassApprovalGuards()
    {
        using var flow = new StoryFlow();
        var (scenario, original) = await flow.Ready();
        var revised = await HistoricalSimulationAcceptanceTests.ChangeWeights(flow, scenario, 75);
        var current = await flow.Simulate(revised);
        var path = OutcomePath(original.GetProperty("simulationRunId").GetGuid());

        static void AssertNotConfirmed(JsonElement body)
        {
            Assert.Equal("NotConfirmed", body.GetProperty("status").GetString());
            Assert.Equal(JsonValueKind.Null, body.GetProperty("award").ValueKind);
            Assert.Empty(body.GetProperty("orders").EnumerateArray());
        }

        AssertNotConfirmed(await StoryFlow.Json(await flow.Manager.GetAsync(path)));
        using var staleApproval = await flow.Approve(original);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, staleApproval.StatusCode);
        using var approved = await flow.Approve(current);
        Assert.Equal(HttpStatusCode.Created, approved.StatusCode);
        AssertNotConfirmed(await StoryFlow.Json(await flow.Manager.GetAsync(path)));

        using var denied = await flow.Analyst.GetAsync(path);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var notFound = await flow.Manager.GetAsync(OutcomePath(Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);
    }

    private static string PreviewPath(JsonElement run) =>
        $"/api/v1/evaluation-scenarios/{run.GetProperty("scenarioId")}/distributed-simulations/preview";

    private static string OutcomePath(Guid runId) => $"/api/v1/simulations/{runId}/approval-outcome";
}
