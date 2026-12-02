using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using SmartQuote.Modules.EvaluationSimulation.Application.Ports;
using SmartQuote.Modules.EvaluationSimulation.Application.Views;

namespace SmartQuote.Modules.EvaluationSimulation.Infrastructure.Export;

internal sealed class OpenXmlSimulationWorkbookExporter : ISimulationWorkbookExporter
{
    public byte[] Export(HistoricalSimulationView simulation, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(buffer, SpreadsheetDocumentType.Workbook))
        {
            var workbook = document.AddWorkbookPart();
            workbook.Workbook = new Workbook(new Sheets());

            object?[][] summary =
            [
                ["ID de ejecución", simulation.RunId],
                ["Solicitud", simulation.RequestId],
                ["Escenario", simulation.ScenarioId],
                ["Versión de criterios", simulation.CriteriaVersion],
                ["Revisión técnica", simulation.TechnicalRevision],
                ["Modo", simulation.Mode],
                ["Fecha de ejecución UTC", simulation.ExecutedAt],
                ["Fecha comercial evaluada", simulation.OperationDate],
                ["Huella de entrada", simulation.InputFingerprint],
                ["Oferta líder", simulation.Leader.QuotationId],
                ["Puntaje líder registrado", simulation.Leader.Score],
                ["Ofertas con el mismo puntaje líder registrado", string.Join(", ", simulation.Leader.QuotationsWithSameStoredScore)],
                ["Definición exacta de criterios", simulation.HasCriteriaDefinition ? "Disponible" : "No disponible en esta ejecución"],
                ["Moneda de origen", simulation.ExchangeRate?.SourceCurrency],
                ["Moneda de destino", simulation.ExchangeRate?.TargetCurrency],
                ["Tipo de cambio", simulation.ExchangeRate?.Rate],
                ["Clase de tasa", simulation.ExchangeRate?.RateType],
                ["Fuente de la tasa", simulation.ExchangeRate?.Source],
                ["Publicación de la tasa", simulation.ExchangeRate?.PublishedOn],
                ["Consulta de la tasa UTC", simulation.ExchangeRate?.RetrievedAt]
            ];
            IEnumerable<object?[]> summaryRows = summary;
            if (simulation.Distribution is { } distribution)
                summaryRows = summaryRows.Concat([
                    ["Total asignado (PEN)", distribution.TotalPen],
                    ["Cobertura completa", distribution.CanApprove ? "Sí" : "No"],
                    ["Ítems sin cobertura", string.Join(", ", distribution.UncoveredItemIds)]
                ]);

            WriteSheet(workbook, "Resumen", ["Dato", "Valor"], summaryRows.Select(row =>
                new object?[] { row[0], row[1] ?? "No disponible" }), cancellationToken);

            var criteria = simulation.Criteria.ToDictionary(c => c.Id);
            WriteSheet(workbook, "Criterios",
                ["ID", "Nombre", "Categoría", "Modo", "Destino", "Operador", "Umbral", "Unidad", "Peso (%)"],
                simulation.Criteria.Select(c => new object?[] { c.Id, c.Name, c.Category, c.Mode, c.TargetField,
                    c.Operator, c.ExpectedValue, c.Unit, c.Weight }), cancellationToken);

            WriteSheet(workbook, "Ofertas",
                ["Cotización", "Versión de oferta", "Proveedor", "Identificación fiscal", "Estado en la evaluación", "Posición",
                    "Puntaje", "Moneda original", "Total original", "Total comparable (PEN)", "Plazo (días)", "Válida hasta"],
                simulation.Quotations.OrderBy(q => q.Rank ?? int.MaxValue).ThenBy(q => q.QuotationId, StringComparer.Ordinal)
                    .Select(q => new object?[] { q.QuotationId, q.Version, q.SupplierName, q.SupplierTaxIdentifier, q.Status,
                        q.Rank, q.Score, q.OriginalCurrency, q.OriginalTotal, q.ComparableTotalPen,
                        q.DeliveryLeadTimeDays, q.ValidUntil }), cancellationToken);

            WriteSheet(workbook, "Partidas ofertadas",
                ["Cotización", "Línea", "Ítem solicitado", "Descripción", "Cantidad", "Unidad", "Moneda original", "Precio unitario original"],
                simulation.Quotations.SelectMany(q => q.Lines.Select(l => new object?[] { q.QuotationId,
                    l.Number, l.ItemId, l.Description, l.Quantity, l.Unit, q.OriginalCurrency, l.UnitPrice })), cancellationToken);

            if (simulation.Distribution is { } distributed)
            {
                var suppliers = simulation.Quotations.ToDictionary(q => q.QuotationId, q => q.SupplierName);
                WriteSheet(workbook, "Asignaciones",
                    ["Ítem solicitado", "Descripción", "Proveedor", "Identificación fiscal", "Cotización", "ID de línea",
                        "Cantidad", "Unidad", "Moneda original", "Precio unitario original", "Total original",
                        "Precio unitario (PEN)", "Importe asignado (PEN)", "Puntaje por ítem", "Plazo (días)"],
                    distributed.Allocations.Select(a => new object?[] { a.ItemId, a.Description, a.SupplierName,
                        a.SupplierTaxIdentifier, a.QuotationId, a.LineId, a.Quantity, a.Unit, a.OriginalCurrency,
                        a.OriginalUnitPrice, a.OriginalTotal, a.PenUnitPrice, a.AmountPen, a.Score, a.DeliveryLeadTimeDays }), cancellationToken);
                WriteSheet(workbook, "Candidatos por ítem",
                    ["Ítem solicitado", "Cotización", "Proveedor", "ID de línea", "Elegibilidad", "Puntaje por ítem", "Motivos de exclusión"],
                    distributed.Candidates.Select(c => new object?[] { c.ItemId, c.QuotationId, suppliers.GetValueOrDefault(c.QuotationId),
                        c.LineId, c.IsEligible ? "Elegible" : "Excluido", c.IsEligible ? c.Score : null, string.Join(" / ", c.Exclusions) }),
                    cancellationToken);
            }
            else
            {
                WriteSheet(workbook, "Aportes por criterio",
                    ["Cotización", "ID de criterio", "Criterio", "Cumplimiento", "Puntaje normalizado", "Aporte ponderado", "Explicación"],
                    simulation.Quotations.SelectMany(q => q.Criteria.Select(r => new object?[] { q.QuotationId,
                        r.CriterionId, criteria.GetValueOrDefault(r.CriterionId)?.Name, r.Passed ? "Sí" : "No", r.NormalizedScore,
                        r.WeightedContribution, r.Explanation })), cancellationToken);
                WriteSheet(workbook, "Exclusiones",
                    ["Cotización", "ID de criterio", "Código", "Motivo"],
                    simulation.Quotations.SelectMany(q => q.Exclusions.Select(r => new object?[] { q.QuotationId,
                        r.CriterionId, r.Code, r.Explanation })), cancellationToken);
            }
            workbook.Workbook.Save();
        }
        return buffer.ToArray();
    }

    private static void WriteSheet(WorkbookPart workbook, string name, string[] headers, IEnumerable<object?[]> rows, CancellationToken ct)
    {
        var sheet = workbook.AddNewPart<WorksheetPart>();
        using (var writer = OpenXmlWriter.Create(sheet))
        {
            writer.WriteStartElement(new Worksheet());
            var columns = new Columns(headers.Select((header, index) => new Column
            {
                Min = (uint)index + 1, Max = (uint)index + 1, Width = Math.Clamp(header.Length + 4, 18, 40), CustomWidth = true
            }));
            writer.WriteElement(columns);
            writer.WriteStartElement(new SheetData());
            WriteRow(writer, headers);
            foreach (var row in rows)
            {
                ct.ThrowIfCancellationRequested();
                WriteRow(writer, row);
            }
            writer.WriteEndElement();
            writer.WriteEndElement();
        }
        var sheets = workbook.Workbook.GetFirstChild<Sheets>()!;
        sheets.Append(new Sheet { Id = workbook.GetIdOfPart(sheet), SheetId = (uint)sheets.ChildElements.Count + 1, Name = name });
    }

    private static void WriteRow(OpenXmlWriter writer, IEnumerable<object?> values)
    {
        writer.WriteStartElement(new Row());
        foreach (var value in values) writer.WriteElement(ToCell(value));
        writer.WriteEndElement();
    }

    private static Cell ToCell(object? value) => value switch
    {
        null => new Cell(),
        decimal or int or long => new Cell { DataType = CellValues.Number, CellValue = new CellValue(
            Convert.ToString(value, CultureInfo.InvariantCulture)!) },
        DateTimeOffset timestamp => TextCell(timestamp.UtcDateTime.ToString("O", CultureInfo.InvariantCulture)),
        DateOnly date => TextCell(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
        _ => TextCell(value.ToString()!)
    };

    private static Cell TextCell(string text) => new(new InlineString(new Text(text)
        { Space = SpaceProcessingModeValues.Preserve })) { DataType = CellValues.InlineString };
}
