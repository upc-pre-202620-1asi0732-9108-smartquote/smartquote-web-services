using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SmartQuote.API.Shared.Domain.Model.ValueObjects;
using SmartQuote.API.SupplyRequests.Infrastructure.Persistence.EFC.Configuration;
using SmartQuote.Modules.IdentityAccess.Domain.Model.Aggregates;
using SmartQuote.Modules.IdentityAccess.Domain.Model.Enums;
using SmartQuote.Modules.IdentityAccess.Infrastructure.Persistence.EFC.Configuration;
using Xunit;

namespace SmartQuote.Integration.Tests;

public sealed partial class RequestWorkflowAcceptanceTests
{
    private const string ManualDrafts = "/api/v1/purchase-request-drafts";

    private static object DraftPayload(DateTimeOffset now, string? protein = null, decimal quantity = 800, int dueDays = 5) => new
    {
        requiredDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(dueDays)), priority = "High",
        items = new[] { new { description = "Alimento de prueba", quantity, unitOfMeasure = "kg",
            requirements = new[] { new { name = "Proteína cruda", @operator = "GreaterThanOrEqual", expectedValue = protein,
                unitOfMeasure = "%", isMandatory = true } } } }
    };

    private static async Task<(Guid Schedule, Guid Request, Guid Occurrence)> GenerateRecurringDraft(StoryFlow f, WorkflowClock clock)
    {
        var schedule = (await Schedule(f, clock)).GetProperty("id").GetGuid();
        Assert.Equal(1, await Process(f, schedule));
        var occurrence = (await ReadSchedule(f, schedule)).GetProperty("occurrences")[0];
        return (schedule, occurrence.GetProperty("requestId").GetGuid(), occurrence.GetProperty("id").GetGuid());
    }

    [Fact, Trait("Story", "US-TB02"), Trait("Scenario", "E1")]
    public async Task AnOccurrenceCanBeEditedWithoutChangingItsSchedule()
    {
        var clock = Clock(); using var f = new StoryFlow(clock); await Seed(f);
        var ids = await GenerateRecurringDraft(f, clock);
        var path = $"/api/v1/purchase-requests/{ids.Request}/draft";
        var initial = await StoryFlow.Json(await f.Production.GetAsync(path));
        var expectedVersion = initial.GetProperty("version").GetInt64();
        var content = DraftPayload(clock.Now, "21");
        await StoryFlow.Json(await f.Production.PutAsJsonAsync(path + "/capture", new { expectedVersion, content }));
        var restored = await StoryFlow.Json(await f.Production.GetAsync(path));
        Assert.Equal(ids.Occurrence, restored.GetProperty("scheduleOccurrenceId").GetGuid());
        Assert.Equal(800, restored.GetProperty("content").GetProperty("items")[0].GetProperty("quantity").GetDecimal());
        Assert.Equal("21", restored.GetProperty("content").GetProperty("items")[0].GetProperty("requirements")[0].GetProperty("expectedValue").GetString());
        var schedule = await ReadSchedule(f, ids.Schedule);
        Assert.Equal(1000, schedule.GetProperty("items")[0].GetProperty("quantity").GetDecimal());
        using var stale = await f.Production.PutAsJsonAsync(path + "/capture", new { expectedVersion, content });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
    }

    [Fact, Trait("Story", "US-TB02"), Trait("Scenario", "E2")]
    public async Task IncompleteOccurrencePreservesCaptureAndReturnsTheMissingRequirementPath()
    {
        var clock = Clock(); using var f = new StoryFlow(clock); await Seed(f);
        var ids = await GenerateRecurringDraft(f, clock);
        var request = $"/api/v1/purchase-requests/{ids.Request}";
        var saved = await StoryFlow.Json(await f.Production.PutAsJsonAsync(request + "/draft/capture",
            new { expectedVersion = 1, content = DraftPayload(clock.Now) }));
        using var denied = await f.Production.PostAsJsonAsync(request + "/submit", new { expectedVersion = saved.GetProperty("version") });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, denied.StatusCode);
        var problem = await denied.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(problem.GetProperty("errors").TryGetProperty("items[0].requirements[0].expectedValue", out _));
        var restored = await StoryFlow.Json(await f.Production.GetAsync(request + "/draft"));
        Assert.Equal("Draft", restored.GetProperty("status").GetString());
        Assert.Equal(800, restored.GetProperty("content").GetProperty("items")[0].GetProperty("quantity").GetDecimal());
        Assert.Equal(saved.GetProperty("version").GetInt64(), restored.GetProperty("version").GetInt64());
    }

    [Fact, Trait("Story", "US-TB02"), Trait("Scenario", "E3")]
    public async Task SubmittingOneOccurrenceDoesNotChangeTheNextGeneratedDraft()
    {
        var clock = Clock(); using var f = new StoryFlow(clock); await Seed(f);
        var ids = await GenerateRecurringDraft(f, clock);
        var request = $"/api/v1/purchase-requests/{ids.Request}";
        var saved = await StoryFlow.Json(await f.Production.PutAsJsonAsync(request + "/draft/capture",
            new { expectedVersion = 1, content = DraftPayload(clock.Now, "21") }));
        var submitted = await StoryFlow.Json(await f.Production.PostAsJsonAsync(request + "/submit", new { expectedVersion = saved.GetProperty("version") }));
        Assert.Equal(ids.Request, submitted.GetProperty("requestId").GetGuid());
        Assert.Equal(800, submitted.GetProperty("items")[0].GetProperty("quantity").GetDecimal());
        clock.Now = clock.Now.AddDays(7);
        Assert.Equal(1, await Process(f, ids.Schedule));
        var schedule = await ReadSchedule(f, ids.Schedule);
        var next = schedule.GetProperty("occurrences")[1];
        Assert.NotEqual(ids.Occurrence, next.GetProperty("id").GetGuid());
        var draft = await StoryFlow.Json(await f.Production.GetAsync($"/api/v1/purchase-requests/{next.GetProperty("requestId")}/draft"));
        Assert.Equal(1000, draft.GetProperty("content").GetProperty("items")[0].GetProperty("quantity").GetDecimal());
    }

    [Fact, Trait("Story", "US-TB09"), Trait("Scenario", "E1")]
    public async Task ManualDraftIsRecoverableInAnotherSessionAndAbsentFromPurchasing()
    {
        var clock = Clock(); using var f = new StoryFlow(clock); await Seed(f);
        var created = await StoryFlow.Json(await f.Production.PostAsJsonAsync(ManualDrafts, DraftPayload(clock.Now)), HttpStatusCode.Created);
        var draftId = created.GetProperty("draftId").GetGuid();
        using var fresh = f.Client("ProductionSpecialist", f.ProductionId);
        var listed = await StoryFlow.Json(await fresh.GetAsync(ManualDrafts));
        Assert.Contains(listed.EnumerateArray(), entry => entry.GetProperty("draftId").GetGuid() == draftId);
        var restored = await StoryFlow.Json(await fresh.GetAsync($"{ManualDrafts}/{draftId}"));
        Assert.Equal(800, restored.GetProperty("content").GetProperty("items")[0].GetProperty("quantity").GetDecimal());
        using var deniedList = await f.Analyst.GetAsync(ManualDrafts);
        Assert.Equal(HttpStatusCode.Forbidden, deniedList.StatusCode);
        using var notRegistered = await f.Analyst.GetAsync($"/api/v1/purchase-requests/{draftId}");
        Assert.Equal(HttpStatusCode.NotFound, notRegistered.StatusCode);
        using var scope = f.Factory.Services.CreateScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<SupplyRequestsDbContext>().PurchaseRequests
            .AnyAsync(request => request.RequesterId == new UserId(f.ProductionId)));
    }

    [Fact, Trait("Story", "US-TB09"), Trait("Scenario", "E2")]
    public async Task CompletingAndSubmittingFromTwoSessionsCreatesOnePurchaseRequest()
    {
        var clock = Clock(); using var f = new StoryFlow(clock); await Seed(f);
        var created = await StoryFlow.Json(await f.Production.PostAsJsonAsync(ManualDrafts, new { }), HttpStatusCode.Created);
        var path = $"{ManualDrafts}/{created.GetProperty("draftId")}";
        using var incomplete = await f.Production.PostAsJsonAsync(path + "/submit", new { expectedVersion = 1 });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, incomplete.StatusCode);
        var completed = await StoryFlow.Json(await f.Production.PutAsJsonAsync(path,
            new { expectedVersion = 1, content = DraftPayload(clock.Now, "20") }));
        var submit = new { expectedVersion = completed.GetProperty("version") };
        using var second = f.Client("ProductionSpecialist", f.ProductionId);
        var responses = await Task.WhenAll(f.Production.PostAsJsonAsync(path + "/submit", submit), second.PostAsJsonAsync(path + "/submit", submit));
        try
        {
            Assert.Contains(responses, response => response.StatusCode == HttpStatusCode.OK);
            Assert.All(responses, response => Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict));
        }
        finally { foreach (var response in responses) response.Dispose(); }

        var replay = await StoryFlow.Json(await second.PostAsJsonAsync(path + "/submit", submit));
        var receipt = await StoryFlow.Json(await second.GetAsync(path));
        Assert.Equal("Submitted", receipt.GetProperty("status").GetString());
        Assert.Equal(receipt.GetProperty("requestId").GetGuid(), replay.GetProperty("requestId").GetGuid());
        var visible = await StoryFlow.Json(await f.Analyst.GetAsync($"/api/v1/purchase-requests/{replay.GetProperty("requestId")}"));
        Assert.Equal("Submitted", visible.GetProperty("status").GetString());
        using var scope = f.Factory.Services.CreateScope();
        Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<SupplyRequestsDbContext>().PurchaseRequests
            .CountAsync(request => request.RequesterId == new UserId(f.ProductionId)));
    }

    [Fact, Trait("Story", "US-TB09"), Trait("Scenario", "E3")]
    public async Task ASecondSpecialistCannotReadEditOrSubmitTheOwnersDraft()
    {
        var clock = Clock(); using var f = new StoryFlow(clock); await Seed(f);
        var strangerId = Guid.NewGuid();
        using (var scope = f.Factory.Services.CreateScope())
        {
            var iam = scope.ServiceProvider.GetRequiredService<IdentityAccessDbContext>();
            iam.UserAccounts.Add(new UserAccount(new(strangerId), $"{strangerId:N}@workflow.test", "Other specialist",
                "NotUsedForPasswordLogin", [SmartQuoteRole.ProductionSpecialist], clock.Now, AccountStatus.Active));
            await iam.SaveChangesAsync();
        }
        var created = await StoryFlow.Json(await f.Production.PostAsJsonAsync(ManualDrafts, DraftPayload(clock.Now, "20")), HttpStatusCode.Created);
        var path = $"{ManualDrafts}/{created.GetProperty("draftId")}";
        using var stranger = f.Client("ProductionSpecialist", strangerId);
        Assert.Empty((await StoryFlow.Json(await stranger.GetAsync(ManualDrafts))).EnumerateArray());
        using var get = await stranger.GetAsync(path);
        using var edit = await stranger.PutAsJsonAsync(path, new { expectedVersion = 1, content = DraftPayload(clock.Now, "21") });
        using var send = await stranger.PostAsJsonAsync(path + "/submit", new { expectedVersion = 1 });
        foreach (var response in new[] { get, edit, send })
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.DoesNotContain("Alimento de prueba", await response.Content.ReadAsStringAsync());
        }
    }
}
