using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Reqnroll;
using SmartQuote.API.Shared.Domain;
using SmartQuote.API.Shared.Domain.Model.ValueObjects;
using SmartQuote.Modules.QuotationIntake.Domain.Model.Aggregates;
using SmartQuote.Modules.QuotationIntake.Domain.Model.Enums;
using SmartQuote.Modules.QuotationIntake.Domain.Model.ValueObjects;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit;

namespace SmartQuote.Bdd.Tests.Steps;

public sealed partial class PurchaseFlowSteps
{
    private const string ReviewFragment = "Confirmed unit price 98.50";
    private PoultryQuote _conflictedQuote = null!;
    private ExtractedFieldCandidate _chosen = null!;
    private JsonElement _reviewQuote;
    private string _reviewQuotePath = "";
    private string _documentHash = "";
    private Guid _reviewFieldId;

    [Given("a quotation with two supported conflicting price candidates")]
    public void GivenSupportedConflict()
    {
        var hash = new string('a', 64);
        var request = new PurchaseRequestReference(Guid.NewGuid().ToString());
        var supplier = new SupplierReference("test", "Test Supplier", "20123456789");
        _conflictedQuote = PoultryQuote.Create(request, supplier, new("test.pdf", "application/pdf", "fixture", hash));
        _conflictedQuote.BeginExtraction();
        var first = new ExtractedFieldCandidate(Guid.NewGuid(), "100", new(hash, 1, "Unit price 100", 0));
        _chosen = new ExtractedFieldCandidate(Guid.NewGuid(), "98.50", new(hash, 2, ReviewFragment, 0));
        _conflictedQuote.ApplyExtraction(new(supplier, new DateOnly(2099, 1, 1), "PEN", 3,
            [new("Feed", 1, "kg", null, [])], [new("lines[0].unitPrice", "100", 1, 1, "Unit price 100", false, [first, _chosen])]));
    }

    [When("purchasing attempts confirmation before choosing")]
    public void WhenConfirmingWithoutSelecting() =>
        Assert.Throws<DomainException>(() => _conflictedQuote.Confirm(new UserId(Guid.NewGuid()), new Dictionary<Guid, string>()));

    [Then("the quote remains pending verification")]
    public void ThenQuoteStaysPending()
    {
        Assert.Equal(QuotationStatus.RequiresVerification, _conflictedQuote.Status);
        Assert.True(_conflictedQuote.Fields.Single(f => f.FieldPath == "lines[0].unitPrice").HasPendingConflict);
    }

    [When("purchasing chooses the candidate citing page two")]
    public void WhenChoosingTheCandidate() =>
        _conflictedQuote.ResolveFieldConflict(_conflictedQuote.Fields.Single(f => f.HasPendingConflict).Id, _chosen.Id,
            new UserId(Guid.NewGuid()), "Documented decision");

    [Then("both candidates and the selection are preserved in the review")]
    public void ThenCandidatesAndSelectionArePreserved()
    {
        var field = _conflictedQuote.Fields.Single(f => f.FieldPath == "lines[0].unitPrice");
        Assert.Equal(_chosen.Id, field.SelectedCandidateId);
        Assert.Equal(2, field.Candidates!.Count);
        Assert.Equal(_chosen.Evidence, Assert.Single(field.Corrections).Evidence);
        Assert.Equal(98.50m, _conflictedQuote.Lines[0].UnitPrice);
    }

    [Given("an uploaded PDF processed for a field correction")]
    public async Task GivenAnUploadedPdfForFieldCorrection()
    {
        await GivenRequestAcceptsQuotations();
        var pdf = new PdfDocumentBuilder();
        var font = pdf.AddStandard14Font(Standard14Font.Helvetica);
        pdf.AddPage(595, 842).AddText(ReviewFragment, 12, new PdfPoint(40, 720), font);
        using var form = new MultipartFormDataContent();
        using var file = new ByteArrayContent(pdf.Build());
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "file", "evidence-review.pdf");
        using var upload = Authorized(HttpMethod.Post, $"/api/v1/purchase-requests/{_requestId}/quotations", "PurchaseAnalyst");
        upload.Content = form;
        using var response = await _http.SendAsync(upload);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var registered = await ReadJsonAsync(response);
        _reviewQuotePath = $"/api/v1/quotations/{registered.GetProperty("quotationId")}";
        using var process = Authorized(HttpMethod.Post, _reviewQuotePath + "/process", "PurchaseAnalyst");
        using var processed = await _http.SendAsync(process);
        Assert.Equal(HttpStatusCode.OK, processed.StatusCode);
        _reviewQuote = await ReadJsonAsync(processed);
        _reviewFieldId = _reviewQuote.GetProperty("fields").EnumerateArray()
            .Single(f => f.GetProperty("fieldPath").GetString() == "lines[0].unitPrice").GetProperty("fieldId").GetGuid();
        var page = await SendAsync(HttpMethod.Get, _reviewQuotePath + "/document/pages/1", "PurchaseAnalyst");
        Assert.Equal(HttpStatusCode.OK, page.Status);
        _documentHash = page.Body.GetProperty("documentSha256").GetString()!;
    }

    [When("purchasing submits a fragment from a different document version")]
    public async Task WhenCorrectionUsesAnotherVersion() =>
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await SaveReviewCorrection(new string('a', 64)));

    [Then("the quotation version is unchanged")]
    public async Task ThenTheVersionHasNotChanged()
    {
        var current = await SendAsync(HttpMethod.Get, _reviewQuotePath, "PurchaseAnalyst");
        Assert.Equal(HttpStatusCode.OK, current.Status);
        Assert.Equal(_reviewQuote.GetProperty("version").GetInt64(), current.Body.GetProperty("version").GetInt64());
    }

    [When("purchasing submits the same fragment from the stored document version")]
    public async Task WhenCorrectionUsesTheStoredVersion() =>
        Assert.Equal(HttpStatusCode.NoContent, await SaveReviewCorrection(_documentHash));

    [Then("the correction retains the verified PDF anchor")]
    public async Task ThenTheVerifiedAnchorIsPersisted()
    {
        var current = await SendAsync(HttpMethod.Get, _reviewQuotePath, "PurchaseAnalyst");
        var field = current.Body.GetProperty("fields").EnumerateArray().Single(f => f.GetProperty("fieldId").GetGuid() == _reviewFieldId);
        var correction = Assert.Single(field.GetProperty("corrections").EnumerateArray());
        var evidence = correction.GetProperty("evidence");
        Assert.Equal(_documentHash, evidence.GetProperty("documentSha256").GetString());
        Assert.Equal(ReviewFragment, evidence.GetProperty("fragment").GetString());
    }

    private async Task<HttpStatusCode> SaveReviewCorrection(string hash)
    {
        using var request = Authorized(HttpMethod.Put, $"{_reviewQuotePath}/fields/{_reviewFieldId}", "PurchaseAnalyst");
        request.Content = JsonContent.Create(new { value = "98.50", reason = "Checked PDF", expectedVersion = _reviewQuote.GetProperty("version"),
            evidence = new { documentSha256 = hash, pageNumber = 1, fragment = ReviewFragment } });
        using var response = await _http.SendAsync(request);
        return response.StatusCode;
    }
}
