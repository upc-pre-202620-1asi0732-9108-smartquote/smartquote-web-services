using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Reqnroll;
using Xunit;

namespace SmartQuote.Bdd.Tests.Steps;

public sealed partial class PurchaseFlowSteps
{
    private const string DraftsPath = "/api/v1/purchase-request-drafts";
    private string _draftToken = "";
    private string _draftPath = "";
    private Guid _occurrenceId;
    private long _draftVersion;
    private Guid _submittedDraftRequest;

    [Given("an active specialist for the draft scenarios")]
    public async Task GivenAnActiveSpecialistForDrafts()
    {
        const string password = "TestOnly!Drafts$2026Strong";
        var setup = await SendAsync(HttpMethod.Get, "/api/v1/iam/auth/registration-status", "PurchaseManager");
        if (setup.Body.GetProperty("initialSetupRequired").GetBoolean())
        {
            var bootstrap = await SendJsonAsync(HttpMethod.Post, "/api/v1/iam/auth/register",
                new { email = $"bootstrap-{Guid.NewGuid():N}@example.test", displayName = "Draft manager", password, role = "PurchaseManager" },
                "PurchaseManager");
            Assert.Contains(bootstrap.Status, new[] { HttpStatusCode.Created, HttpStatusCode.Conflict });
        }
        var email = $"draft-{Guid.NewGuid():N}@example.test";
        var registered = await SendJsonAsync(HttpMethod.Post, "/api/v1/iam/auth/register",
            new { email, displayName = "Draft specialist", password, role = "ProductionSpecialist" }, "ProductionSpecialist");
        Assert.Equal(HttpStatusCode.Created, registered.Status);
        var user = registered.Body.GetProperty("userId").GetGuid();
        var approved = await SendJsonAsync(HttpMethod.Post, $"/api/v1/iam/registration-requests/{user}/approve",
            new { role = "ProductionSpecialist" }, "PurchaseManager");
        Assert.Equal(HttpStatusCode.OK, approved.Status);
        var login = await SendJsonAsync(HttpMethod.Post, "/api/v1/iam/auth/login", new { email, password }, "ProductionSpecialist");
        Assert.Equal(HttpStatusCode.OK, login.Status);
        _draftToken = login.Body.GetProperty("accessToken").GetString()!;
    }

    [When("the specialist saves a manual draft without the protein value")]
    public async Task WhenTheSpecialistSavesAnIncompleteManualDraft()
    {
        var response = await DraftSendAsync(HttpMethod.Post, DraftsPath, DraftData(null));
        Assert.Equal(HttpStatusCode.Created, response.Status);
        _draftPath = $"{DraftsPath}/{response.Body.GetProperty("draftId")}";
        _draftVersion = response.Body.GetProperty("version").GetInt64();
    }

    [Then("the draft is private and can be resumed by its owner")]
    public async Task ThenTheOwnerCanResumeThePrivateDraft()
    {
        var owner = await DraftSendAsync(HttpMethod.Get, _draftPath);
        Assert.Equal(HttpStatusCode.OK, owner.Status);
        Assert.Equal("Draft", owner.Body.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, owner.Body.GetProperty("requestId").ValueKind);
        Assert.Equal(800, owner.Body.GetProperty("content").GetProperty("items")[0].GetProperty("quantity").GetInt32());
        var denied = await SendAsync(HttpMethod.Get, _draftPath, "PurchaseAnalyst");
        Assert.Equal(HttpStatusCode.Forbidden, denied.Status);
    }

    [When("the specialist completes and submits the manual draft twice")]
    public async Task WhenTheSpecialistCompletesAndSubmitsTheDraftTwice()
    {
        var edit = await DraftSendAsync(HttpMethod.Put, _draftPath, new { expectedVersion = _draftVersion, content = DraftData("21") });
        Assert.Equal(HttpStatusCode.OK, edit.Status);
        var submit = new { expectedVersion = edit.Body.GetProperty("version").GetInt64() };
        var first = await DraftSendAsync(HttpMethod.Post, _draftPath + "/submit", submit);
        var retry = await DraftSendAsync(HttpMethod.Post, _draftPath + "/submit", submit);
        Assert.Equal(HttpStatusCode.OK, first.Status);
        Assert.Equal(HttpStatusCode.OK, retry.Status);
        _submittedDraftRequest = first.Body.GetProperty("requestId").GetGuid();
        Assert.Equal(_submittedDraftRequest, retry.Body.GetProperty("requestId").GetGuid());
    }

    [Then("both submissions return the same registered request")]
    public async Task ThenPurchasingCanReadThatRequest()
    {
        var request = await SendAsync(HttpMethod.Get, $"/api/v1/purchase-requests/{_submittedDraftRequest}", "PurchaseAnalyst");
        Assert.Equal(HttpStatusCode.OK, request.Status);
        Assert.Equal("Submitted", request.Body.GetProperty("status").GetString());
    }

    [Given("the recurring worker has generated a draft")]
    public async Task GivenTheRecurringWorkerGeneratedADraft()
    {
        var created = await DraftSendAsync(HttpMethod.Post, "/api/v1/recurring-request-schedules", new
        {
            startDate = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-5)), intervalDays = 7, requiredDateOffsetDays = 3,
            timeZoneId = "America/Lima", priority = "Normal", items = DraftData("20").GetProperty("items")
        });
        Assert.Equal(HttpStatusCode.Created, created.Status);
        var path = $"/api/v1/recurring-request-schedules/{created.Body.GetProperty("id")}";
        for (var timeout = DateTime.UtcNow.AddSeconds(45); DateTime.UtcNow < timeout; await Task.Delay(500))
        {
            var schedule = await DraftSendAsync(HttpMethod.Get, path);
            Assert.Equal(HttpStatusCode.OK, schedule.Status);
            var occurrences = schedule.Body.GetProperty("occurrences");
            if (occurrences.GetArrayLength() == 0) continue;
            _occurrenceId = occurrences[0].GetProperty("id").GetGuid();
            _draftPath = $"/api/v1/purchase-requests/{occurrences[0].GetProperty("requestId")}";
            var draft = await DraftSendAsync(HttpMethod.Get, _draftPath + "/draft");
            Assert.Equal(HttpStatusCode.OK, draft.Status);
            _draftVersion = draft.Body.GetProperty("version").GetInt64();
            return;
        }
        throw new InvalidOperationException("The recurrence worker did not generate the draft in time.");
    }

    [When("the specialist saves an occurrence without the protein value")]
    public async Task WhenTheSpecialistSavesAnIncompleteOccurrence()
    {
        var edit = await DraftSendAsync(HttpMethod.Put, _draftPath + "/draft/capture",
            new { expectedVersion = _draftVersion, content = DraftData(null) });
        Assert.Equal(HttpStatusCode.OK, edit.Status);
        _draftVersion = edit.Body.GetProperty("version").GetInt64();
    }

    [Then("submission identifies the missing field and preserves the occurrence draft")]
    public async Task ThenTheIncompleteOccurrenceIsPreserved()
    {
        var submitted = await DraftSendAsync(HttpMethod.Post, _draftPath + "/submit", new { expectedVersion = _draftVersion });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, submitted.Status);
        Assert.True(submitted.Body.GetProperty("errors").TryGetProperty("items[0].requirements[0].expectedValue", out _));
        var draft = await DraftSendAsync(HttpMethod.Get, _draftPath + "/draft");
        Assert.Equal(HttpStatusCode.OK, draft.Status);
        Assert.Equal("Draft", draft.Body.GetProperty("status").GetString());
        Assert.Equal(_occurrenceId, draft.Body.GetProperty("scheduleOccurrenceId").GetGuid());
    }

    private static JsonElement DraftData(string? protein) => JsonSerializer.SerializeToElement(new
    {
        requiredDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5)), priority = "Normal",
        items = new[] { new { description = "Test feed", quantity = 800, unitOfMeasure = "kg",
            requirements = new[] { new { name = "Protein", @operator = "GreaterThanOrEqual", expectedValue = protein,
                unitOfMeasure = "%", isMandatory = true } } } }
    });

    private async Task<(HttpStatusCode Status, JsonElement Body)> DraftSendAsync(HttpMethod method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _draftToken);
        if (body is not null) request.Content = JsonContent.Create(body);
        using var response = await _http.SendAsync(request);
        return (response.StatusCode, await ReadJsonAsync(response));
    }
}
