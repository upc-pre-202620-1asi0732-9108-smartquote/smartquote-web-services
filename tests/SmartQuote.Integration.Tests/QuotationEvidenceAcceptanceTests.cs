using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SmartQuote.Modules.QuotationIntake.Application.AgentContracts;
using SmartQuote.Modules.QuotationIntake.Application.Ports;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit;

namespace SmartQuote.Integration.Tests;

[Collection("API integration"), Trait("Category", "Integration")]
public sealed class QuotationEvidenceAcceptanceTests
{
    private static StoryFlow Fixture() => new(enableSuppliers: false, overrides: services =>
    {
        services.RemoveAll<IQuoteExtractionAgent>();
        services.AddSingleton<IQuoteExtractionAgent>(new DocumentEvidenceAgent());
    });

    [Fact, Trait("Story", "US-TB06"), Trait("Scenario", "E1")]
    public async Task SupportedConflictsBlockConfirmationAndSimulationAndUnbackedCandidatesAreDiscarded()
    {
        using var f = Fixture(); await f.Create(collecting: true);
        var conflicted = await UploadAsync(f, "conflict.pdf");
        var field = Price(conflicted);
        var id = conflicted.GetProperty("quotationId");
        Assert.Equal("Unresolved", field.GetProperty("status").GetString());
        Assert.True(field.GetProperty("hasPendingConflict").GetBoolean());
        Assert.Equal(JsonValueKind.Null, field.GetProperty("currentValue").ValueKind);
        Assert.Equal(JsonValueKind.Null, conflicted.GetProperty("lines")[0].GetProperty("unitPrice").ValueKind);
        var candidates = field.GetProperty("candidates").EnumerateArray().ToArray();
        Assert.Equal(new[] { "4.2", "5.1" }, candidates.Select(c => c.GetProperty("value").GetString()!).Order().ToArray());
        Assert.Equal(new[] { 1, 2 }, candidates.Select(c => c.GetProperty("evidence").GetProperty("pageNumber").GetInt32()).Order().ToArray());
        using var oldCorrection = await f.Analyst.PutAsJsonAsync($"/api/v1/quotations/{id}/fields/{field.GetProperty("fieldId")}",
            new { value = "4.20", reason = "Bypass test", expectedVersion = conflicted.GetProperty("version") });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, oldCorrection.StatusCode);
        using var rejected = await ConfirmAsync(f, conflicted);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, rejected.StatusCode);
        var scenario = await f.Scenario();
        await f.Status("Evaluation");
        using var simulation = await f.Analyst.PostAsync($"/api/v1/evaluation-scenarios/{scenario.GetProperty("scenarioId")}/simulations", null);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, simulation.StatusCode);
        Assert.Contains("At least two eligible quotations", await simulation.Content.ReadAsStringAsync());
    }

    [Fact, Trait("Story", "US-TB06"), Trait("Scenario", "E2")]
    public async Task ChoosingACandidatePreservesAllReferencesAndAllowsNormalConfirmation()
    {
        using var f = Fixture(); await f.Create(collecting: true);
        var quote = await UploadAsync(f, "conflict.pdf");
        var field = Price(quote);
        var quotationId = quote.GetProperty("quotationId");
        var candidate = field.GetProperty("candidates").EnumerateArray()
            .Single(c => c.GetProperty("value").GetString() == "5.1");
        var candidateId = candidate.GetProperty("id").GetGuid();
        var path = $"/api/v1/quotations/{quotationId}/fields/{field.GetProperty("fieldId")}/conflict-resolution";
        using var wrong = await f.Analyst.PostAsJsonAsync(path, new { candidateId = Guid.NewGuid(), reason = "Wrong ID", expectedVersion = quote.GetProperty("version") });
        Assert.Equal(HttpStatusCode.NotFound, wrong.StatusCode);
        using var resolved = await f.Analyst.PostAsJsonAsync(path, new { candidateId, reason = "Signed revision on page 2", expectedVersion = quote.GetProperty("version") });
        Assert.Equal(HttpStatusCode.NoContent, resolved.StatusCode);
        quote = await StoryFlow.Json(await f.Analyst.GetAsync($"/api/v1/quotations/{quotationId}"));
        field = Price(quote);
        Assert.False(field.GetProperty("hasPendingConflict").GetBoolean());
        Assert.Equal(candidateId, field.GetProperty("selectedCandidateId").GetGuid());
        Assert.Equal(2, field.GetProperty("candidates").GetArrayLength());
        var correction = Assert.Single(field.GetProperty("corrections").EnumerateArray());
        Assert.Equal(f.AnalystId, correction.GetProperty("correctedBy").GetGuid());
        Assert.Equal("Signed revision on page 2", correction.GetProperty("reason").GetString());
        Assert.Equal(2, correction.GetProperty("evidence").GetProperty("pageNumber").GetInt32());
        Assert.Equal(5.1m, quote.GetProperty("lines")[0].GetProperty("unitPrice").GetDecimal());
        using var confirmed = await ConfirmAsync(f, quote);
        Assert.Equal(HttpStatusCode.NoContent, confirmed.StatusCode);
    }

    [Fact, Trait("Story", "US-TB07"), Trait("Scenario", "E1")]
    public async Task ExactCorrectionReferenceIsVerifiedAndPersisted()
    {
        using var f = Fixture(); await f.Create(collecting: true);
        var quote = await UploadAsync(f, "correction.pdf");
        var id = quote.GetProperty("quotationId");
        const string fragment = "Unit price PEN 4.25";
        var page = await StoryFlow.Json(await f.Analyst.GetAsync($"/api/v1/quotations/{id}/document/pages/2"));
        Assert.Equal(2, page.GetProperty("pageNumber").GetInt32());
        Assert.Equal(2, page.GetProperty("pageCount").GetInt32());
        var hash = page.GetProperty("documentSha256").GetString();
        var text = page.GetProperty("text").GetString()!;
        var offset = text.IndexOf(fragment, StringComparison.Ordinal);
        Assert.True(offset >= 0);
        using var edited = await ChangeAsync(f, quote, hash, 2, fragment, offset);
        Assert.Equal(HttpStatusCode.NoContent, edited.StatusCode);
        var updated = await StoryFlow.Json(await f.Analyst.GetAsync($"/api/v1/quotations/{id}"));
        var price = Price(updated);
        Assert.Equal("4.20", price.GetProperty("originalValue").GetString());
        var audit = Assert.Single(price.GetProperty("corrections").EnumerateArray());
        Assert.Equal("4.25", audit.GetProperty("correctedValue").GetString());
        Assert.Equal(f.AnalystId, audit.GetProperty("correctedBy").GetGuid());
        Assert.Equal(hash, audit.GetProperty("evidence").GetProperty("documentSha256").GetString());
        Assert.Equal(fragment, audit.GetProperty("evidence").GetProperty("fragment").GetString());
        Assert.Equal(offset, audit.GetProperty("evidence").GetProperty("offset").GetInt32());
    }

    [Fact, Trait("Story", "US-TB07"), Trait("Scenario", "E2")]
    public async Task WrongDocumentPageFragmentAndOffsetDoNotPersistACorrection()
    {
        using var f = Fixture(); await f.Create(collecting: true);
        var quote = await UploadAsync(f, "correction.pdf");
        var id = quote.GetProperty("quotationId");
        var page = await StoryFlow.Json(await f.Analyst.GetAsync($"/api/v1/quotations/{id}/document/pages/2"));
        var hash = page.GetProperty("documentSha256").GetString();
        foreach (var anchor in new[] { (new string('f', 64), 2, "Unit price PEN 4.25", (int?)null),
            (hash, 99, "Unit price PEN 4.25", (int?)null), (hash, 2, "This text is absent", (int?)null),
            (hash, 2, "Unit price PEN 4.25", (int?)4), (hash, 2, "Repeated note", (int?)null) })
        {
            using var rejected = await ChangeAsync(f, quote, anchor.Item1, anchor.Item2, anchor.Item3, anchor.Item4);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, rejected.StatusCode);
        }
        var stored = await StoryFlow.Json(await f.Analyst.GetAsync($"/api/v1/quotations/{id}"));
        Assert.Equal(quote.GetProperty("version").GetInt64(), stored.GetProperty("version").GetInt64());
        Assert.Empty(Price(stored).GetProperty("corrections").EnumerateArray());
    }

    private static JsonElement Price(JsonElement quotation) => quotation.GetProperty("fields").EnumerateArray()
        .Single(field => field.GetProperty("fieldPath").GetString() == "lines[0].unitPrice");

    private static async Task<JsonElement> UploadAsync(StoryFlow f, string name)
    {
        using var upload = StoryFlow.File(name, content: DocumentEvidenceAgent.CreatePdf(name));
        var result = await StoryFlow.Json(await f.Analyst.PostAsync($"/api/v1/purchase-requests/{f.RequestId}/quotations", upload), HttpStatusCode.Created);
        return await f.Process(result.GetProperty("quotationId").GetGuid(), verify: false);
    }

    private static Task<HttpResponseMessage> ConfirmAsync(StoryFlow f, JsonElement quote) =>
        f.Analyst.PostAsJsonAsync($"/api/v1/quotations/{quote.GetProperty("quotationId")}/confirm", new
        {
            expectedVersion = quote.GetProperty("version"),
            lineMappings = new[] { new { lineId = quote.GetProperty("lines")[0].GetProperty("lineId"),
                requestedItemId = f.Request.GetProperty("items")[0].GetProperty("itemId") } }
        });

    private static Task<HttpResponseMessage> ChangeAsync(StoryFlow f, JsonElement quote, string? hash, int page, string fragment, int? offset) =>
        f.Analyst.PutAsJsonAsync($"/api/v1/quotations/{quote.GetProperty("quotationId")}/fields/{Price(quote).GetProperty("fieldId")}",
            new { value = "4.25", reason = "Checked on the PDF", expectedVersion = quote.GetProperty("version"),
                evidence = new { documentSha256 = hash, pageNumber = page, fragment, offset } });

    private sealed class DocumentEvidenceAgent : IQuoteExtractionAgent
    {
        private static readonly DateOnly ValidUntil = new(2099, 1, 1);
        private const string Supplier = "Peruvian Feed Supplier";
        private const string TaxId = "20123456789";
        private static readonly string[] Header =
        [
            $"Supplier {Supplier}", $"Tax ID {TaxId}", $"Valid until {ValidUntil:yyyy-MM-dd}", "Currency PEN",
            "Delivery in 3 days", "Feed sample", "Quantity 1000 kg", "Unit price PEN 4.20", "Crude protein 21%"
        ];

        internal static byte[] CreatePdf(string name)
        {
            var document = new PdfDocumentBuilder();
            var font = document.AddStandard14Font(Standard14Font.Helvetica);
            var first = document.AddPage(595, 842);
            for (var i = 0; i < Header.Length; i++) first.AddText(Header[i], 12, new PdfPoint(50, 790 - i * 20), font);
            var second = document.AddPage(595, 842);
            var correction = name.StartsWith("conflict", StringComparison.Ordinal) ? "Signed revision unit price PEN 5.10" : "Unit price PEN 4.25";
            second.AddText(correction, 12, new PdfPoint(50, 790), font);
            second.AddText("Repeated note", 12, new PdfPoint(50, 770), font);
            second.AddText("Repeated note", 12, new PdfPoint(50, 750), font);
            return document.Build();
        }

        public Task<ExtractionResult> ExtractAsync(QuotationDocument document, PurchaseRequestReferenceData request, CancellationToken ct = default)
        {
            ExtractedFieldResult Field(string path, string value, int index) => new(path, value, 1, 1, Header[index], true);
            var price = Field("lines[0].unitPrice", "4.20", 7);
            if (document.FileName.StartsWith("conflict", StringComparison.Ordinal))
                price = price with { Candidates =
                [
                    new("4.200", 1, Header[7]),
                    new("5.10", 2, "Signed revision unit price PEN 5.10"),
                    new("7.50", 2, "Fake fragment"),
                    new("999.50", 2, "Signed revision unit price PEN 5.10")
                ] };
            return Task.FromResult(new ExtractionResult(Supplier, TaxId, ValidUntil, "PEN", 3,
                [new("Feed sample", 1000m, "kg", 4.20m, [new("Proteína mínima", "21", "%")])],
                [Field("supplier.businessName", Supplier, 0), Field("supplier.taxIdentifier", TaxId, 1),
                    Field("validUntil", ValidUntil.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), 2),
                    Field("currency", "PEN", 3), Field("deliveryLeadTimeDays", "3", 4),
                    Field("lines[0].description", "Feed sample", 5), Field("lines[0].quantity", "1000", 6),
                    Field("lines[0].unitOfMeasure", "kg", 6), price, Field("lines[0].specifications[0].value", "21", 8)]));
        }
    }
}
