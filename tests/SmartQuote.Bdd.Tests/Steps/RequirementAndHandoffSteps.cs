using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Reqnroll;
using Xunit;

namespace SmartQuote.Bdd.Tests.Steps;

public sealed partial class PurchaseFlowSteps
{
    private sealed record BddAccount(Guid Id, string Token);
    private static readonly SemaphoreSlim AccountsLock = new(1);
    private static Dictionary<string, BddAccount> Accounts { get; } = new();
    private string _collaborationRequestPath = "";
    private string _proposalPath = "";
    private JsonElement _collaborationRequest;
    private JsonElement _clarification;
    private JsonElement _proposal;

    private async Task<BddAccount> ActiveAccountAsync(string role, string? purpose = null)
    {
        await AccountsLock.WaitAsync();
        try
        {
            var key = $"{_http.BaseAddress}|{role}|{purpose}";
            if (Accounts.TryGetValue(key, out var active)) return active;
            const string password = "TestOnly!Collaboration$2026Strong";
            var email = $"bdd-{Guid.NewGuid():N}@example.test";
            var registered = await SendJsonAsync(HttpMethod.Post, "/api/v1/iam/auth/register",
                new { email, displayName = $"BDD {role}", password, role }, role);
            Assert.Equal(HttpStatusCode.Created, registered.Status);
            var user = registered.Body.GetProperty("userId").GetGuid();
            if (registered.Body.GetProperty("status").GetString() == "Pending")
            {
                var approved = await SendJsonAsync(HttpMethod.Post, $"/api/v1/iam/registration-requests/{user}/approve",
                    new { role }, "PurchaseManager");
                Assert.Equal(HttpStatusCode.OK, approved.Status);
            }
            var login = await SendJsonAsync(HttpMethod.Post, "/api/v1/iam/auth/login", new { email, password }, role);
            Assert.Equal(HttpStatusCode.OK, login.Status);
            return Accounts[key] = new(user, login.Body.GetProperty("accessToken").GetString()!);
        }
        finally { AccountsLock.Release(); }
    }

    private async Task<BddAccount> DraftSpecialistAsync()
    {
        await ActiveAccountAsync("PurchaseManager");
        return await ActiveAccountAsync("ProductionSpecialist");
    }

    [Given("a case with an open technical clarification")]
    public async Task GivenAnOpenTechnicalClarification()
    {
        var specialist = await DraftSpecialistAsync();
        _draftToken = specialist.Token;
        var created = await DraftSendAsync(HttpMethod.Post, "/api/v1/purchase-requests", DraftData("20"));
        Assert.Equal(HttpStatusCode.Created, created.Status);
        _collaborationRequest = created.Body;
        _collaborationRequestPath = $"/api/v1/purchase-requests/{created.Body.GetProperty("requestId")}";
        var item = created.Body.GetProperty("items")[0];
        var analyst = await ActiveAccountAsync("PurchaseAnalyst");
        var opened = await DraftSendAsync(HttpMethod.Post, _collaborationRequestPath + "/clarifications", new
        {
            itemId = item.GetProperty("itemId"), requirementId = item.GetProperty("requirements")[0].GetProperty("requirementId"),
            specialistId = specialist.Id, question = "Review the protein minimum.", expectedVersion = created.Body.GetProperty("version")
        }, analyst.Token);
        Assert.Equal(HttpStatusCode.Created, opened.Status);
        _clarification = opened.Body;
        _proposalPath = $"/api/v1/technical-clarifications/{_clarification.GetProperty("id")}/requirement-proposals";
    }

    [When("the specialist proposes a new technical minimum")]
    public async Task WhenTheSpecialistProposesANewMinimum()
    {
        var proposed = await DraftSendAsync(HttpMethod.Post, _proposalPath, new
        {
            expectedValue = "21", reason = "Updated specification", expectedClarificationVersion = _clarification.GetProperty("version"),
            expectedRequestVersion = _collaborationRequest.GetProperty("version")
        });
        Assert.Equal(HttpStatusCode.Created, proposed.Status);
        _proposal = proposed.Body;
    }

    [Then("the original requirement remains active")]
    public async Task ThenTheOriginalRequirementRemainsActive()
    {
        Assert.Equal("Pending", _proposal.GetProperty("status").GetString());
        var request = await DraftSendAsync(HttpMethod.Get, _collaborationRequestPath);
        Assert.Equal("20", request.Body.GetProperty("items")[0].GetProperty("requirements")[0].GetProperty("expectedValue").GetString());
    }

    [When("the manager accepts the proposal")]
    public async Task WhenTheManagerAcceptsTheProposal()
    {
        var manager = await ActiveAccountAsync("PurchaseManager");
        var decided = await DraftSendAsync(HttpMethod.Post, $"{_proposalPath}/{_proposal.GetProperty("id")}/decision",
            new { decision = "Accept", reason = "Technical review completed", expectedVersion = _proposal.GetProperty("version") }, manager.Token);
        Assert.Equal(HttpStatusCode.OK, decided.Status);
        Assert.Equal(manager.Id, decided.Body.GetProperty("decidedBy").GetGuid());
    }

    [Then("the request records the new technical revision")]
    public async Task ThenTheRequestRecordsTheNewRevision()
    {
        var request = await DraftSendAsync(HttpMethod.Get, _collaborationRequestPath);
        Assert.Equal(1, request.Body.GetProperty("technicalRevision").GetInt64());
        Assert.Equal("21", request.Body.GetProperty("items")[0].GetProperty("requirements")[0].GetProperty("expectedValue").GetString());
    }

    [When("the manager reassigns the case with a next step and context note")]
    public async Task WhenTheManagerReassignsTheCase()
    {
        var manager = await ActiveAccountAsync("PurchaseManager");
        var first = await ActiveAccountAsync("PurchaseAnalyst");
        var next = await ActiveAccountAsync("PurchaseAnalyst", "receiving");
        var route = _collaborationRequestPath + "/assignment";
        var assigned = await DraftSendAsync(HttpMethod.Put, route, new
            { analystId = first.Id, expectedVersion = _collaborationRequest.GetProperty("version") }, manager.Token);
        Assert.Equal(HttpStatusCode.OK, assigned.Status);
        var moved = await DraftSendAsync(HttpMethod.Put, route, new
        {
            analystId = next.Id, expectedVersion = assigned.Body.GetProperty("version"), reason = "Coverage",
            nextStep = "Review the clarification", contextNote = "Production already received the question"
        }, manager.Token);
        Assert.Equal(HttpStatusCode.OK, moved.Status);
    }

    [Then("the new analyst can resume from the handoff")]
    public async Task ThenTheNewAnalystCanResumeFromTheHandoff()
    {
        var next = await ActiveAccountAsync("PurchaseAnalyst", "receiving");
        var request = await DraftSendAsync(HttpMethod.Get, _collaborationRequestPath, token: next.Token);
        Assert.Equal(HttpStatusCode.OK, request.Status);
        Assert.Equal("Submitted", request.Body.GetProperty("status").GetString());
        var handoff = request.Body.GetProperty("currentHandoff");
        Assert.Equal(next.Id, handoff.GetProperty("analystId").GetGuid());
        Assert.Equal("Review the clarification", handoff.GetProperty("nextStep").GetString());
        Assert.Equal("Production already received the question", handoff.GetProperty("contextNote").GetString());
    }
}
