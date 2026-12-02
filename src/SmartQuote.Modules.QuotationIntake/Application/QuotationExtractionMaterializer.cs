using System.Globalization;
using SmartQuote.Modules.QuotationIntake.Application.AgentContracts;
using SmartQuote.Modules.QuotationIntake.Domain.Model.Aggregates;
using SmartQuote.Modules.QuotationIntake.Domain.Model.ValueObjects;

namespace SmartQuote.Modules.QuotationIntake.Application;

internal static class QuotationExtractionMaterializer
{
    internal static ExtractedQuotationData Build(PoultryQuote quote, ExtractionResult result,
        QuotationEvidenceReview review, decimal minimumConfidence)
    {
        var supplied = result.Fields.GroupBy(field => field.FieldPath, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<ExtractedFieldResult>)group.ToArray(), StringComparer.OrdinalIgnoreCase);
        var extracted = new List<ExtractedFieldData>();
        string? Review(string path, string? value, bool mustReview = false)
        {
            if (!supplied.TryGetValue(path, out var fields))
            {
                if (mustReview)
                    extracted.Add(new(path, null, 0, 1, "Field not located in the source document.", false, RequiresReview: true));
                return null;
            }
            var data = review.Evaluate(path, value ?? fields[0].Value, fields, minimumConfidence, result.SyntheticEvidence);
            extracted.Add(data with { RequiresReview = mustReview });
            // Keep ordinary unconfirmed suggestions visible in the field details. Never place disputed
            // values in the structured amounts, dates, or identities used by the purchasing flow.
            return data.IsResolved ? value ?? data.Value : null;
        }

        var supplierName = Review("supplier.businessName", result.Supplier);
        var tax = Review("supplier.taxIdentifier", result.SupplierTaxIdentifier);
        var validity = Review("validUntil", result.ValidUntil?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        var currency = Review("currency", result.Currency);
        var delivery = Review("deliveryLeadTimeDays", result.DeliveryLeadTimeDays?.ToString(CultureInfo.InvariantCulture));

        var lines = result.Lines.Select((line, index) =>
        {
            var path = $"lines[{index}]";
            var description = Review(path + ".description", line.Description);
            var quantity = Review(path + ".quantity", line.Quantity?.ToString(CultureInfo.InvariantCulture));
            var unit = Review(path + ".unitOfMeasure", line.UnitOfMeasure);
            var unitPrice = Review(path + ".unitPrice", line.UnitPrice?.ToString(CultureInfo.InvariantCulture));
            var specifications = new List<QuotedSpecification>();
            for (var specIndex = 0; specIndex < line.Specifications.Count; specIndex++)
            {
                var spec = line.Specifications[specIndex];
                if (string.IsNullOrWhiteSpace(spec.Name) || string.IsNullOrWhiteSpace(spec.Value)) continue;
                var originalPath = $"{path}.specifications[{specIndex}].value";
                Review(originalPath, spec.Value, mustReview: !result.SyntheticEvidence);
                var compactPath = $"{path}.specifications[{specifications.Count}].value";
                if (extracted.Count > 0 && extracted[^1].FieldPath == originalPath)
                    extracted[^1] = extracted[^1] with { FieldPath = compactPath };
                // A proposed spec stays editable. A real extraction without verifiable evidence
                // cannot be confirmed until the required review field is resolved.
                specifications.Add(new(spec.Name, spec.Value, spec.UnitOfMeasure));
            }
            return new ExtractedLineData(description, quantity is null ? null : line.Quantity, unit,
                unitPrice is null ? null : line.UnitPrice, specifications);
        }).ToArray();

        return new ExtractedQuotationData(
            new SupplierReference(quote.Supplier.SupplierId, supplierName ?? quote.Supplier.BusinessName,
                tax ?? quote.Supplier.TaxIdentifier),
            validity is null ? null : result.ValidUntil,
            currency?.Trim().ToUpperInvariant(),
            delivery is null ? null : result.DeliveryLeadTimeDays, lines, extracted);
    }
}
