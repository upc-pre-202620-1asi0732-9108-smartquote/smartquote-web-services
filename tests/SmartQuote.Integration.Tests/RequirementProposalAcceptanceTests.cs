using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace SmartQuote.Integration.Tests;

public sealed partial class RequestWorkflowAcceptanceTests
{
    private static string ProposalPath(JsonElement clarification) =>
        $"/api/v1/technical-clarifications/{clarification.GetProperty("id")}/requirement-proposals";

    private static async Task<JsonElement> Propose(StoryFlow f, JsonElement clarification, string expectedValue = "21")
    {
        var request = await Current(f);
        return await StoryFlow.Json(await f.Production.PostAsJsonAsync(ProposalPath(clarification),
            new { expectedValue, reason = "Technical recommendation", expectedClarificationVersion = clarification.GetProperty("version"),
                expectedRequestVersion = request.GetProperty("version") }), HttpStatusCode.Created);
    }

    private static Task<HttpResponseMessage> Decide(HttpClient client, JsonElement clarification, JsonElement proposal, string decision = "Accept") =>
        client.PostAsJsonAsync($"{ProposalPath(clarification)}/{proposal.GetProperty("id")}/decision",
            new { decision, reason = "Reviewed supporting specification", expectedVersion = proposal.GetProperty("version") });

    [Fact, Trait("Story", "US-TB01"), Trait("Scenario", "E1")]
    public async Task ProposalStoresBothSpecificationsWithoutChangingTheRequestOrAllowingDirectRevision()
    {
        using var f = new StoryFlow(); await Seed(f); await f.Create();
        var clarification = await Ask(f);
        var before = await Current(f);
        var proposal = await Propose(f, clarification);
        Assert.Equal("Pending", proposal.GetProperty("status").GetString());
        Assert.Equal(f.ProductionId, proposal.GetProperty("proposedBy").GetGuid());
        Assert.Equal(clarification.GetProperty("id").GetGuid(), proposal.GetProperty("clarificationId").GetGuid());
        Assert.Equal("20", proposal.GetProperty("previous").GetProperty("expectedValue").GetString());
        Assert.Equal("21", proposal.GetProperty("proposed").GetProperty("expectedValue").GetString());
        Assert.Equal("%", proposal.GetProperty("proposed").GetProperty("unitOfMeasure").GetString());
        var records = await StoryFlow.Json(await f.Manager.GetAsync(ProposalPath(clarification)));
        Assert.Equal(proposal.GetProperty("id").GetGuid(), Assert.Single(records.EnumerateArray()).GetProperty("id").GetGuid());
        using var direct = await f.Production.PostAsJsonAsync($"/api/v1/technical-clarifications/{clarification.GetProperty("id")}/requirement-revisions",
            new { specification = RevisedSpecification(), reason = "Attempt direct revision" });
        Assert.Equal(HttpStatusCode.Gone, direct.StatusCode);
        using var unauthorized = await Decide(f.Production, clarification, proposal);
        Assert.Equal(HttpStatusCode.Forbidden, unauthorized.StatusCode);
        var after = await Current(f);
        Assert.Equal(before.GetProperty("version").GetInt64(), after.GetProperty("version").GetInt64());
        Assert.Equal("20", after.GetProperty("items")[0].GetProperty("requirements")[0].GetProperty("expectedValue").GetString());
        Assert.Equal(before.GetProperty("technicalRevision").GetInt64(), after.GetProperty("technicalRevision").GetInt64());
    }

    [Fact, Trait("Story", "US-TB01"), Trait("Scenario", "E2")]
    public async Task RejectingAProposalKeepsTheSimulatedDecisionCurrent()
    {
        using var f = new StoryFlow(); await Seed(f); var (_, run) = await f.Ready();
        var clarification = await Ask(f);
        var proposal = await Propose(f, clarification);
        var decided = await StoryFlow.Json(await Decide(f.Manager, clarification, proposal, "Reject"));
        Assert.Equal("Rejected", decided.GetProperty("status").GetString());
        Assert.Equal(f.ManagerId, decided.GetProperty("decidedBy").GetGuid());
        Assert.Equal("Reviewed supporting specification", decided.GetProperty("decisionReason").GetString());
        Assert.Equal(JsonValueKind.Null, decided.GetProperty("appliedTechnicalRevision").ValueKind);
        var stored = await StoryFlow.Json(await f.Analyst.GetAsync($"/api/v1/simulations/{run.GetProperty("simulationRunId")}"));
        Assert.True(stored.GetProperty("isCurrent").GetBoolean());
        var request = await Current(f);
        Assert.Equal(0, request.GetProperty("technicalRevision").GetInt64());
    }

    [Fact, Trait("Story", "US-TB01"), Trait("Scenario", "E2")]
    public async Task AcceptingARevisionAndIssuingAnOrderFromTheOldRunCannotBothSucceed()
    {
        using var f = new StoryFlow(); await Seed(f); var (_, run) = await f.Ready();
        var clarification = await Ask(f);
        var proposal = await Propose(f, clarification);
        var outcomes = await Task.WhenAll(Decide(f.Manager, clarification, proposal), f.Approve(run));
        using var decision = outcomes[0];
        using var order = outcomes[1];
        Assert.True(decision.StatusCode == HttpStatusCode.OK || order.StatusCode == HttpStatusCode.Created);
        Assert.False(decision.StatusCode == HttpStatusCode.OK && order.StatusCode == HttpStatusCode.Created);
        var stored = await Current(f);
        if (order.StatusCode == HttpStatusCode.Created)
        {
            Assert.Equal("Ordered", stored.GetProperty("status").GetString());
            Assert.Equal(0, stored.GetProperty("technicalRevision").GetInt64());
        }
        else
        {
            Assert.Equal("Evaluation", stored.GetProperty("status").GetString());
            Assert.Equal(1, stored.GetProperty("technicalRevision").GetInt64());
        }
    }

    [Fact, Trait("Story", "US-TB01"), Trait("Scenario", "E3")]
    public async Task ApplyingAnotherTechnicalRevisionMakesAPendingProposalStale()
    {
        using var f = new StoryFlow(); await Seed(f);
        await f.Create(payload: new { requiredDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(7)), priority = "Normal",
            items = new[] { new { description = "Feed", quantity = 100, unitOfMeasure = "kg",
                requirements = new[] {
                    new { name = "Protein", @operator = "GreaterThanOrEqual", expectedValue = "20", unitOfMeasure = "%", isMandatory = true },
                    new { name = "Fiber", @operator = "LessThanOrEqual", expectedValue = "7", unitOfMeasure = "%", isMandatory = true }
                } } } });
        var first = await Ask(f);
        var current = await Current(f);
        var item = current.GetProperty("items")[0];
        var second = await StoryFlow.Json(await f.Analyst.PostAsJsonAsync($"/api/v1/purchase-requests/{f.RequestId}/clarifications",
            new { itemId = item.GetProperty("itemId"), requirementId = item.GetProperty("requirements")[1].GetProperty("requirementId"),
                specialistId = f.ProductionId, question = "Review the fiber maximum.", expectedVersion = current.GetProperty("version") }), HttpStatusCode.Created);

        var stale = await Propose(f, first);
        var fresh = await Propose(f, second, "6");
        Assert.Equal("Accepted", (await StoryFlow.Json(await Decide(f.Manager, second, fresh))).GetProperty("status").GetString());
        using var rejected = await Decide(f.Manager, first, stale);
        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
        var problem = await rejected.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("technical_proposal_outdated", problem.GetProperty("code").GetString());
        Assert.Equal(0, problem.GetProperty("baseTechnicalRevision").GetInt64());
        Assert.Equal(1, problem.GetProperty("currentTechnicalRevision").GetInt64());
        var records = await StoryFlow.Json(await f.Manager.GetAsync(ProposalPath(first)));
        Assert.Equal("Pending", records[0].GetProperty("status").GetString());
        Assert.Equal(1, (await Current(f)).GetProperty("technicalRevision").GetInt64());
    }

    [Fact, Trait("Story", "US-TB05"), Trait("Scenario", "E1")]
    public async Task ReassignmentRequiresContextAndCapturesBothAnalysts()
    {
        using var f = new StoryFlow(); var nextAnalyst = Guid.NewGuid(); await Seed(f, nextAnalyst); await f.Create();
        var path = $"/api/v1/purchase-requests/{f.RequestId}/assignment";
        var assigned = await StoryFlow.Json(await f.Manager.PutAsJsonAsync(path, new { analystId = f.AnalystId, expectedVersion = 1 }));
        var expectedVersion = assigned.GetProperty("version");
        using var incomplete = await f.Manager.PutAsJsonAsync(path, new { analystId = nextAnalyst, expectedVersion, reason = "Load balance" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, incomplete.StatusCode);
        var moved = await StoryFlow.Json(await f.Manager.PutAsJsonAsync(path, new { analystId = nextAnalyst, expectedVersion,
            reason = "Load balance", nextStep = "Compare verified offers", contextNote = "Check the lead time first" }));
        var handoff = moved.GetProperty("currentHandoff");
        Assert.Equal(f.AnalystId, handoff.GetProperty("previousAnalystId").GetGuid());
        Assert.Equal(nextAnalyst, handoff.GetProperty("analystId").GetGuid());
        Assert.Equal(f.ManagerId, handoff.GetProperty("assignedBy").GetGuid());
        Assert.Equal("Compare verified offers", handoff.GetProperty("nextStep").GetString());
        Assert.True(handoff.GetProperty("assignedAt").TryGetDateTimeOffset(out _));
    }

    [Fact, Trait("Story", "US-TB05"), Trait("Scenario", "E2")]
    public async Task NewAnalystCanResumeFromTheHandoffAndReadPriorRecordsWithoutAStateChange()
    {
        using var f = new StoryFlow(); var nextAnalyst = Guid.NewGuid(); await Seed(f, nextAnalyst); var (_, run) = await f.Ready();
        var requestPath = $"/api/v1/purchase-requests/{f.RequestId}";
        var before = await Current(f);
        var assigned = await StoryFlow.Json(await f.Manager.PutAsJsonAsync(requestPath + "/assignment", new
            { analystId = f.AnalystId, expectedVersion = before.GetProperty("version") }));
        await StoryFlow.Json(await f.Manager.PutAsJsonAsync(requestPath + "/assignment", new
        {
            analystId = nextAnalyst, expectedVersion = assigned.GetProperty("version"), reason = "Coverage",
            nextStep = "Review the saved simulation", contextNote = "Quotes were verified before reassignment"
        }));
        using var next = f.Client("PurchaseAnalyst", nextAnalyst);
        var view = await StoryFlow.Json(await next.GetAsync(requestPath));
        Assert.Equal(before.GetProperty("status").GetString(), view.GetProperty("status").GetString());
        Assert.Equal(before.GetProperty("technicalRevision").GetInt64(), view.GetProperty("technicalRevision").GetInt64());
        var handoff = view.GetProperty("currentHandoff");
        Assert.Equal("Quotes were verified before reassignment", handoff.GetProperty("contextNote").GetString());
        var related = handoff.GetProperty("relatedRecords");
        var saved = await StoryFlow.Json(await next.GetAsync(related.GetProperty("simulations").GetString()));
        Assert.Contains(saved.EnumerateArray(), entry => entry.GetProperty("simulationRunId").GetGuid() == run.GetProperty("simulationRunId").GetGuid() &&
            entry.GetProperty("isCurrent").GetBoolean());
        Assert.Equal(JsonValueKind.Null, (await StoryFlow.Json(await f.Production.GetAsync(requestPath))).GetProperty("currentHandoff").ValueKind);
        Assert.Equal(JsonValueKind.Null, (await StoryFlow.Json(await f.Analyst.GetAsync(requestPath))).GetProperty("currentHandoff").ValueKind);
        var redacted = await StoryFlow.Json(await f.Analyst.GetAsync(requestPath + "/assignment-history"));
        Assert.All(redacted.EnumerateArray(), item => Assert.Equal(JsonValueKind.Null, item.GetProperty("contextNote").ValueKind));
    }
}
