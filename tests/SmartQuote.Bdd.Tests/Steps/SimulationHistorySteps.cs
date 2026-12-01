using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Reqnroll;
using Xunit;

namespace SmartQuote.Bdd.Tests.Steps;

public sealed partial class PurchaseFlowSteps
{
    private Guid _historyOrigin;
    private Guid _historyTarget;
    private JsonElement _historyComparison;

    [Given("a purchase request with two saved simulations using the same offers and different weights")]
    public async Task GivenTwoHistoricalSimulations()
    {
        var request = await SendJsonAsync(HttpMethod.Post, "/api/v1/purchase-requests", NewRequest(), "ProductionSpecialist");
        Assert.Equal(HttpStatusCode.Created, request.Status);
        var requestId = request.Body.GetProperty("requestId").GetGuid();
        var requestPath = $"/api/v1/purchase-requests/{requestId}";
        var version = request.Body.GetProperty("version").GetInt64();
        var itemId = request.Body.GetProperty("items")[0].GetProperty("itemId").GetGuid();
        var requirementId = request.Body.GetProperty("items")[0].GetProperty("requirements")[0].GetProperty("requirementId").GetGuid();
        async Task Advance(string status)
        {
            var changed = await SendJsonAsync(HttpMethod.Put, requestPath + "/status",
                new { nextStatus = status, expectedVersion = version, reason = "History validation" }, "PurchaseAnalyst");
            Assert.Equal(HttpStatusCode.NoContent, changed.Status);
            version = (await SendAsync(HttpMethod.Get, requestPath, "PurchaseAnalyst")).Body.GetProperty("version").GetInt64();
        }

        await Advance("UnderReview");
        await Advance("QuotationCollection");
        for (var i = 0; i < 2; i++) await UploadAndVerifyHistoryQuote(requestPath, itemId);

        object[] Criteria(int price) =>
        [
            new { name = "Document", targetField = requirementId.ToString(), category = "TechnicalCompliance",
                mode = "Mandatory", @operator = "Contains", expectedValue = "a", unitOfMeasure = "", weight = 0, displayOrder = 1 },
            new { name = "Price", targetField = "totalPrice", category = "Price",
                mode = "Weighted", @operator = "LessThanOrEqual", expectedValue = "999999", unitOfMeasure = "PEN", weight = price, displayOrder = 2 },
            new { name = "Lead time", targetField = "deliveryLeadTimeDays", category = "DeliveryTime",
                mode = "Weighted", @operator = "LessThanOrEqual", expectedValue = "30", unitOfMeasure = "days", weight = 100 - price, displayOrder = 3 }
        ];
        var created = await SendJsonAsync(HttpMethod.Post, "/api/v1/evaluation-scenarios",
            new { requestId, criteria = Criteria(70) }, "PurchaseAnalyst");
        Assert.Equal(HttpStatusCode.Created, created.Status);
        await Advance("Evaluation");

        var path = $"/api/v1/evaluation-scenarios/{created.Body.GetProperty("scenarioId")}";
        _historyOrigin = await ExecuteHistoryScenario(path);
        var next = await SendJsonAsync(HttpMethod.Post, path + "/versions", new { criteria = Criteria(20) }, "PurchaseAnalyst");
        Assert.Equal(HttpStatusCode.Created, next.Status);
        _historyTarget = await ExecuteHistoryScenario($"/api/v1/evaluation-scenarios/{next.Body.GetProperty("scenarioId")}");
    }

    private async Task<Guid> UploadAndVerifyHistoryQuote(string requestPath, Guid itemId, bool meetsRequirement = true)
    {
        byte[] bytes;
        // The development extractor uses the PDF hash as a fixture specification. Choose
        // documents that match the BDD request's documented "contains a" test requirement.
        do { bytes = Encoding.ASCII.GetBytes($"%PDF-1.4\n% BDD history {Guid.NewGuid():N}\n%%EOF\n"); }
        while (Convert.ToHexStringLower(SHA256.HashData(bytes))[..8].Contains('a') != meetsRequirement);
        using var form = new MultipartFormDataContent();
        using var pdf = new ByteArrayContent(bytes);
        pdf.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(pdf, "file", "history.pdf");
        using var upload = Authorized(HttpMethod.Post, requestPath + "/quotations", "PurchaseAnalyst");
        upload.Content = form;
        using var uploaded = await _http.SendAsync(upload);
        Assert.Equal(HttpStatusCode.Created, uploaded.StatusCode);
        var quote = await ReadJsonAsync(uploaded);
        var quotePath = $"/api/v1/quotations/{quote.GetProperty("quotationId")}";
        var processed = await SendAsync(HttpMethod.Post, quotePath + "/process", "PurchaseAnalyst");
        Assert.Equal(HttpStatusCode.OK, processed.Status);
        var confirmed = await SendJsonAsync(HttpMethod.Post, quotePath + "/confirm", new
        {
            expectedVersion = processed.Body.GetProperty("version"),
            lineMappings = new[] { new { lineId = processed.Body.GetProperty("lines")[0].GetProperty("lineId"), requestedItemId = itemId } }
        }, "PurchaseAnalyst");
        Assert.Equal(HttpStatusCode.NoContent, confirmed.Status);
        var saved = await SendAsync(HttpMethod.Get, quotePath, "PurchaseAnalyst");
        var supplierPath = $"/api/v1/suppliers/{saved.Body.GetProperty("supplierId")}";
        var supplier = await SendAsync(HttpMethod.Get, supplierPath, "PurchaseManager");
        Assert.Equal(HttpStatusCode.OK, supplier.Status);
        if (supplier.Body.GetProperty("status").GetString() == "Pending")
        {
            var enabled = await SendJsonAsync(HttpMethod.Post, supplierPath + "/enable",
                new { reason = "History test supplier", expectedVersion = supplier.Body.GetProperty("version") }, "PurchaseManager");
            // BDD features share the local stub supplier. A concurrent feature may have enabled it first.
            var updated = enabled.Status == HttpStatusCode.Conflict
                ? await SendAsync(HttpMethod.Get, supplierPath, "PurchaseManager")
                : enabled;
            Assert.Equal(HttpStatusCode.OK, updated.Status);
            Assert.Equal("Enabled", updated.Body.GetProperty("status").GetString());
        }
        return quote.GetProperty("quotationId").GetGuid();
    }

    private async Task<Guid> ExecuteHistoryScenario(string path)
    {
        var executed = await SendAsync(HttpMethod.Post, path + "/simulations", "PurchaseAnalyst");
        Assert.Equal(HttpStatusCode.Created, executed.Status);
        return executed.Body.GetProperty("simulationRunId").GetGuid();
    }

    [When("the manager compares those saved simulations")]
    public async Task WhenTheManagerComparesSavedRuns()
    {
        var response = await SendAsync(HttpMethod.Get,
            $"/api/v1/simulations/{_historyOrigin}/comparison?targetRunId={_historyTarget}", "PurchaseManager");
        Assert.Equal(HttpStatusCode.OK, response.Status);
        _historyComparison = response.Body;
    }

    [Then("the comparison identifies the change in weights without other input differences")]
    public void ThenOnlyWeightsChanged()
    {
        Assert.True(_historyComparison.GetProperty("weightsChanged").GetBoolean());
        Assert.True(_historyComparison.GetProperty("canAttributeChangesToWeights").GetBoolean());
        Assert.Empty(_historyComparison.GetProperty("inputDifferences").EnumerateArray());
    }

    private byte[] _historyWorkbook = [];
    private string? _historyWorkbookName;

    [When("the analyst downloads the original comparison workbook")]
    public async Task WhenDownloadingOriginalComparisonWorkbook()
    {
        using var request = Authorized(HttpMethod.Get, $"/api/v1/simulations/{_historyOrigin}/comparative-export", "PurchaseAnalyst");
        using var response = await _http.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", response.Content.Headers.ContentType?.MediaType);
        _historyWorkbookName = response.Content.Headers.ContentDisposition?.FileName;
        _historyWorkbook = await response.Content.ReadAsByteArrayAsync();
    }

    [Then("the workbook is an Excel export for the original run")]
    public void ThenWorkbookBelongsToTheOriginalRun()
    {
        Assert.Contains($"{_historyOrigin:D}.xlsx", _historyWorkbookName);
        using var archive = new System.IO.Compression.ZipArchive(new MemoryStream(_historyWorkbook));
        var workbook = archive.GetEntry("xl/workbook.xml");
        Assert.NotNull(workbook);
        var summary = archive.GetEntry("xl/worksheets/sheet1.xml");
        Assert.NotNull(summary);
        using var reader = new StreamReader(summary.Open());
        Assert.Contains(_historyOrigin.ToString(), reader.ReadToEnd());
    }
}
