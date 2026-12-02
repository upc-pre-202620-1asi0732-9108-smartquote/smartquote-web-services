using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using DocumentFormat.OpenXml.Validation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SmartQuote.Modules.QuotationIntake.Infrastructure.Persistence.EFC.Configuration;
using Xunit;

namespace SmartQuote.Integration.Tests;

[Collection("API integration"), Trait("Category", "Integration")]
public sealed class HistoricalSimulationAcceptanceTests
{
    private static string RunPath(JsonElement run) => $"/api/v1/simulations/{run.GetProperty("simulationRunId").GetGuid()}";
    private static string ComparePath(JsonElement origin, JsonElement target) =>
        RunPath(origin) + $"/comparison?targetRunId={target.GetProperty("simulationRunId").GetGuid()}";

    [Fact, Trait("Story", "US-TB03"), Trait("Scenario", "E1")]
    public async Task ComparingTwoVersionsAlignsCriteriaByMeaningAndExplainsTheLeaderChange()
    {
        using var flow = new StoryFlow();
        var (scenario, origin) = await flow.Ready("normal.pdf", "expensive-fast.pdf", "noncompliant.pdf");
        var next = await ChangeWeights(flow, scenario, 10);
        var target = await flow.Simulate(next);

        using var denied = await flow.Analyst.GetAsync(ComparePath(origin, target));
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        var compared = await StoryFlow.Json(await flow.Manager.GetAsync(ComparePath(origin, target)));
        Assert.True(compared.GetProperty("canAttributeChangesToWeights").GetBoolean());
        Assert.True(compared.GetProperty("leaderChanged").GetBoolean());
        Assert.False(compared.GetProperty("leadingSupplierChanged").GetBoolean());
        Assert.Empty(compared.GetProperty("inputDifferences").EnumerateArray());
        var supplier = Assert.Single(compared.GetProperty("suppliers").EnumerateArray());
        var offers = supplier.GetProperty("quotations").EnumerateArray().ToArray();
        var oldLeaderId = origin.GetProperty("recommendation").GetProperty("quotationId").GetString();
        var loser = Assert.Single(offers, q => q.GetProperty("quotationId").GetString() == oldLeaderId);
        Assert.Equal(1, loser.GetProperty("baseRank").GetInt32());
        Assert.Equal(2, loser.GetProperty("targetRank").GetInt32());
        Assert.Equal(-1, loser.GetProperty("rankChange").GetInt32());
        Assert.Equal(-0.5m, loser.GetProperty("scoreChange").GetDecimal());
        var price = Assert.Single(loser.GetProperty("contributions").EnumerateArray(), c => c.GetProperty("name").GetString() == "Precio");
        Assert.Equal(0.6m, price.GetProperty("baseContribution").GetDecimal());
        Assert.Equal(0.1m, price.GetProperty("targetContribution").GetDecimal());
        Assert.Equal(-0.5m, price.GetProperty("contributionChange").GetDecimal());
        var excluded = Assert.Single(offers, q => q.GetProperty("baseStatus").GetString() == "Excluded");
        Assert.Equal(JsonValueKind.Null, excluded.GetProperty("baseRank").ValueKind);
        Assert.NotEmpty(excluded.GetProperty("baseExclusions").EnumerateArray());
    }

    [Fact, Trait("Story", "US-TB03"), Trait("Scenario", "E2")]
    public async Task VersionChangeIsIdentifiedAndDifferentRequestsCannotBeCompared()
    {
        using var flow = new StoryFlow();
        var (scenario, origin) = await flow.Ready("normal.pdf", "expensive-fast.pdf");
        var quoteId = Guid.Parse(origin.GetProperty("evaluations")[0].GetProperty("quotationId").GetString()!);
        await ChangeStoredQuotation(flow, quoteId, 8.5m, incrementVersion: true);
        var target = await flow.Simulate(await ChangeWeights(flow, scenario, 20));
        var compared = await StoryFlow.Json(await flow.Manager.GetAsync(ComparePath(origin, target)));
        Assert.False(compared.GetProperty("canAttributeChangesToWeights").GetBoolean());
        Assert.Contains(compared.GetProperty("inputDifferences").EnumerateArray(), difference =>
            difference.GetProperty("code").GetString() == "QUOTATION_VERSION_CHANGED" &&
            difference.GetProperty("quotationId").GetString() == quoteId.ToString());
        Assert.Contains("no se puede atribuir", compared.GetProperty("warning").GetString());
        var (_, otherRequest) = await flow.Ready();
        using var unrelated = await flow.Manager.GetAsync(ComparePath(origin, otherRequest));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unrelated.StatusCode);
    }

    [Fact, Trait("Story", "US-TB08"), Trait("Scenario", "E1")]
    public async Task WorkbookContainsRecordedWeightsAmountsRateExclusionsAndLiteralSupplierText()
    {
        using var flow = new StoryFlow();
        await flow.Create(collecting: true);
        var usd = await flow.Quote("usd.pdf");
        var usdId = usd.GetProperty("quotationId").GetGuid();
        await ChangeStoredQuotation(flow, usdId, 1m, name: "=1+1");
        await flow.Quote("expensive.pdf");
        await flow.Quote("noncompliant.pdf");
        var scenario = await flow.Scenario();
        await flow.Status("Evaluation");
        var run = await flow.Simulate(scenario);

        var calls = flow.Factory.ExchangeRate.Calls;
        flow.Factory.ExchangeRate.Unavailable = true;
        using var download = new HttpRequestMessage(HttpMethod.Get, RunPath(run) + "/comparative-export");
        var origin = Environment.GetEnvironmentVariable("Cors__AllowedOrigins__0") ?? "http://localhost:5173";
        download.Headers.Add("Origin", origin);
        using var response = await flow.Analyst.SendAsync(download);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Content-Disposition", response.Headers.GetValues("Access-Control-Expose-Headers").Single(),
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains(".xlsx", response.Content.Headers.ContentDisposition?.FileName);
        using var document = SpreadsheetDocument.Open(new MemoryStream(await response.Content.ReadAsByteArrayAsync()), false);
        Assert.Empty(new OpenXmlValidator().Validate(document));
        Assert.Equal(run.GetProperty("simulationRunId").GetGuid().ToString(), Text(FindRow(document, "Resumen", "ID de ejecución")[1]));
        Assert.Equal("SUNAT - controlled HTTP boundary", Text(FindRow(document, "Resumen", "Fuente de la tasa")[1]));
        Assert.Equal(3.5m, ParseNumber(FindRow(document, "Resumen", "Tipo de cambio")[1]));
        var criterion = Rows(document, "Criterios").Single(row => Text(row[1]) == "Precio");
        Assert.Equal(60m, ParseNumber(criterion[8]));
        var original = FindRow(document, "Ofertas", usdId.ToString());
        Assert.Equal("USD", Text(original[7]));
        Assert.Equal(1000m, ParseNumber(original[8]));
        Assert.Equal(3500m, ParseNumber(original[9]));
        Assert.Equal(3m, ParseNumber(original[10]));
        Assert.Equal("=1+1", Text(original[2]));
        Assert.Equal(CellValues.InlineString, original[2].DataType?.Value);
        Assert.Empty(document.WorkbookPart!.WorksheetParts.SelectMany(part => part.Worksheet.Descendants<CellFormula>()));
        Assert.Contains(Rows(document, "Exclusiones"), row => Text(row[2]) == "MANDATORY_CRITERION_NOT_MET");
        Assert.Equal(calls, flow.Factory.ExchangeRate.Calls);
        using var forbidden = await flow.Production.GetAsync(RunPath(run) + "/comparative-export");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [Fact, Trait("Story", "US-TB08"), Trait("Scenario", "E2")]
    public async Task ExportOfAnOldRunIsUnchangedAfterEditingTheSourceQuotation()
    {
        using var flow = new StoryFlow();
        var (scenario, run) = await flow.Ready("usd.pdf", "expensive.pdf");
        var quoteId = Guid.Parse(run.GetProperty("evaluations").EnumerateArray()
            .Single(q => q.GetProperty("originalCurrency").GetString() == "USD").GetProperty("quotationId").GetString()!);
        var path = RunPath(run) + "/comparative-export";
        using var before = SpreadsheetDocument.Open(new MemoryStream(await flow.Analyst.GetByteArrayAsync(path)), false);
        var oldOffer = FindRow(before, "Ofertas", quoteId.ToString());
        await ChangeStoredQuotation(flow, quoteId, 99m, incrementVersion: true);
        var newer = await flow.Simulate(await ChangeWeights(flow, scenario, 25));
        using var after = SpreadsheetDocument.Open(new MemoryStream(await flow.Analyst.GetByteArrayAsync(path)), false);
        using var fresh = SpreadsheetDocument.Open(new MemoryStream(await flow.Analyst.GetByteArrayAsync(RunPath(newer) + "/comparative-export")), false);
        var exported = FindRow(after, "Ofertas", quoteId.ToString());
        Assert.Equal(oldOffer.Select(Text), exported.Select(Text));
        Assert.Equal(1000m, ParseNumber(exported[8]));
        Assert.Equal(99_000m, ParseNumber(FindRow(fresh, "Ofertas", quoteId.ToString())[8]));
        Assert.Equal(60m, ParseNumber(Rows(after, "Criterios").Single(row => Text(row[1]) == "Precio")[8]));
        Assert.Equal(25m, ParseNumber(Rows(fresh, "Criterios").Single(row => Text(row[1]) == "Precio")[8]));
    }

    [Fact, Trait("Story", "US-TB08"), Trait("Scenario", "E1")]
    public async Task DistributedExportShowsAllocationsAndNoGlobalRank()
    {
        using var flow = new StoryFlow();
        var distributed = await AdvancedPurchasingAcceptanceTests.Distributed(flow);
        var normal = await flow.Simulate(distributed);
        using var document = SpreadsheetDocument.Open(new MemoryStream(await flow.Analyst.GetByteArrayAsync(RunPath(distributed) + "/comparative-export")), false);
        Assert.Empty(new OpenXmlValidator().Validate(document));
        var allocations = Rows(document, "Asignaciones").Skip(1).ToArray();
        Assert.Equal(2, allocations.Length);
        Assert.All(allocations, row => Assert.True(ParseNumber(row[12]) > 0));
        Assert.All(Rows(document, "Ofertas").Skip(1), row => Assert.Equal("", Text(row[5])));
        using var denied = await flow.Manager.GetAsync(ComparePath(normal, distributed));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, denied.StatusCode);
    }

    internal static async Task<JsonElement> ChangeWeights(StoryFlow flow, JsonElement scenario, decimal price)
    {
        var criteria = JsonNode.Parse(JsonSerializer.Serialize(flow.Criteria()))!;
        criteria[1]!["weight"] = price;
        criteria[2]!["weight"] = 100 - price;
        return await StoryFlow.Json(await flow.Analyst.PostAsJsonAsync(
            $"/api/v1/evaluation-scenarios/{scenario.GetProperty("scenarioId")}/versions", new { criteria }), HttpStatusCode.Created);
    }

    private static async Task ChangeStoredQuotation(StoryFlow flow, Guid quotationId, decimal newPrice, bool incrementVersion = false, string? name = null)
    {
        // The editing fixture changes only current QuotationIntake rows. It never alters the historical simulation.
        using var scope = flow.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotationIntakeDbContext>();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE quotation_intake.quotation_lines SET unit_price = {newPrice} WHERE poultry_quote_id = {quotationId}");
        if (incrementVersion)
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE quotation_intake.poultry_quotes SET version = version + 1 WHERE id = {quotationId}");
        if (name is not null)
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE quotation_intake.poultry_quotes SET supplier_business_name = {name} WHERE id = {quotationId}");
    }

    private static Cell[] FindRow(SpreadsheetDocument document, string sheet, string firstCell) =>
        Rows(document, sheet).Single(row => Text(row[0]) == firstCell);
    private static IEnumerable<Cell[]> Rows(SpreadsheetDocument document, string name)
    {
        var workbook = document.WorkbookPart!;
        var sheet = workbook.Workbook.Descendants<Sheet>().Single(s => s.Name?.Value == name);
        return ((WorksheetPart)workbook.GetPartById(sheet.Id!.Value!)).Worksheet.Descendants<Row>().Select(row => row.Elements<Cell>().ToArray());
    }
    private static string Text(Cell cell) => cell.InnerText;
    private static decimal ParseNumber(Cell cell)
    {
        Assert.Equal(CellValues.Number, cell.DataType?.Value);
        return decimal.Parse(Text(cell), System.Globalization.CultureInfo.InvariantCulture);
    }
}
