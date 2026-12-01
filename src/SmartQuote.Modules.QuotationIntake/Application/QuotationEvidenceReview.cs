using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SmartQuote.API.Shared.Domain;
using SmartQuote.Modules.QuotationIntake.Application.AgentContracts;
using SmartQuote.Modules.QuotationIntake.Domain.Model.ValueObjects;

namespace SmartQuote.Modules.QuotationIntake.Application;

internal sealed class QuotationEvidenceReview(string documentSha256, IReadOnlyList<string> rawPages)
{
    private const int MaxFragmentLength = 600;
    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.CultureInvariant);
    private static readonly Regex DocumentNumber = new(@"(?<!\d)\d+(?:[.,]\d+)*(?!\d)", RegexOptions.CultureInvariant);
    private static readonly string[] DateFormats = ["yyyy-MM-dd", "yyyy/MM/dd", "d/M/yyyy", "d-M-yyyy"];
    private readonly string[] _pages = rawPages.Select(Normalize).ToArray();

    internal static string Normalize(string? text) => Whitespace.Replace((text ?? "").Normalize(NormalizationForm.FormKC), " ").Trim();

    internal string ReadPage(int pageNumber)
    {
        if (pageNumber < 1 || pageNumber > _pages.Length)
            throw new UnprocessableDocumentException("The supplied evidence page does not exist in the stored PDF.");
        return _pages[pageNumber - 1];
    }

    internal QuotationEvidence VerifySelection(int pageNumber, string fragment, int? offset)
    {
        ReadPage(pageNumber);
        return Locate(pageNumber, fragment, offset, requireUnique: true)
            ?? throw new UnprocessableDocumentException("The fragment does not match the specified PDF page and offset, or it occurs more than once. Select an exact offset when the fragment repeats.");
    }

    internal ExtractedFieldData Evaluate(string fieldPath, string? interpretedValue, IReadOnlyList<ExtractedFieldResult> fields,
        decimal minimumConfidence, bool synthetic)
    {
        var primary = fields[0];
        var inputs = fields.SelectMany(field => (field.Candidates ?? []).Take(20)
            .Prepend(new(field.Value, field.PageNumber, field.TextReference)));
        var candidates = new Dictionary<string, ExtractedFieldCandidate>(StringComparer.OrdinalIgnoreCase);
        var interpretedKey = ValueKey(fieldPath, interpretedValue);
        foreach (var input in inputs.Take(80))
        {
            if (string.IsNullOrWhiteSpace(input.Value) || input.Value.Length > 250) continue;
            var key = ValueKey(fieldPath, input.Value);
            if (key is null || candidates.ContainsKey(key)) continue;
            var anchor = Locate(input.PageNumber, input.TextReference, offset: null, requireUnique: true);
            if (anchor is null || !SupportsValue(fieldPath, input.Value, anchor.Fragment)) continue;
            if (candidates.Values.Any(c => c.Evidence.PageNumber == anchor.PageNumber &&
                c.Evidence.Offset == anchor.Offset)) continue;
            candidates.Add(key, new(Guid.NewGuid(), key, anchor));
        }

        var conflict = candidates.Count > 1;
        ExtractedFieldCandidate? supported = null;
        if (interpretedKey is not null) candidates.TryGetValue(interpretedKey, out supported);
        var resolved = !conflict && interpretedKey is not null &&
            fields.Any(f => f.IsResolved && f.Confidence >= minimumConfidence &&
                string.Equals(ValueKey(fieldPath, f.Value), interpretedKey, StringComparison.OrdinalIgnoreCase)) &&
            (synthetic || supported is not null);
        return new(fieldPath, primary.Value, primary.Confidence, supported?.Evidence.PageNumber ?? primary.PageNumber,
            supported?.Evidence.Fragment ?? primary.TextReference, resolved,
            conflict ? candidates.Values.ToArray() : []);
    }

    private QuotationEvidence? Locate(int pageNumber, string? fragment, int? offset, bool requireUnique)
    {
        if (pageNumber < 1 || pageNumber > _pages.Length || fragment is null || fragment.Length > MaxFragmentLength) return null;
        var normalized = Normalize(fragment);
        if (normalized.Length is 0 or > MaxFragmentLength) return null;
        var page = _pages[pageNumber - 1];
        var index = offset ?? page.IndexOf(normalized, StringComparison.OrdinalIgnoreCase);
        if (index < 0 || index > page.Length - normalized.Length ||
            !page.AsSpan(index, normalized.Length).Equals(normalized.AsSpan(), StringComparison.OrdinalIgnoreCase)) return null;
        if (!offset.HasValue && requireUnique && page.IndexOf(normalized, index + 1, StringComparison.OrdinalIgnoreCase) >= 0)
            return null;
        return new(documentSha256, pageNumber, page.Substring(index, normalized.Length), index);
    }

    private static bool IsNumeric(string path) => path.EndsWith(".unitPrice", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".quantity", StringComparison.OrdinalIgnoreCase) || path.Equals("deliveryLeadTimeDays", StringComparison.OrdinalIgnoreCase);

    private static string? ValueKey(string path, string? value)
    {
        var text = Normalize(value);
        if (text.Length == 0) return null;
        if (path.Equals("validUntil", StringComparison.OrdinalIgnoreCase))
            return DateOnly.TryParseExact(text, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
        if (IsNumeric(path) || path.Contains(".specifications[", StringComparison.OrdinalIgnoreCase))
        {
            if (TryNumber(text, out var amount)) return amount.ToString("0.############################", CultureInfo.InvariantCulture);
            if (IsNumeric(path)) return null;
        }
        return text;
    }

    private static bool TryNumber(string text, out decimal value) =>
        decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) ||
        (text.Contains(',') && !text.Contains('.') && decimal.TryParse(text.Replace(',', '.'), NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out value));

    private static bool SupportsValue(string path, string value, string fragment)
    {
        if ((IsNumeric(path) || path.Contains(".specifications[", StringComparison.OrdinalIgnoreCase)) && TryNumber(Normalize(value), out var desired))
            return DocumentNumber.Matches(fragment).Any(number => TryNumber(number.Value, out var actual) && actual == desired ||
                Regex.IsMatch(number.Value, @"^\d{1,3}(?:,\d{3})+\.\d+$") &&
                decimal.TryParse(number.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out actual) && actual == desired ||
                Regex.IsMatch(number.Value, @"^\d{1,3}(?:,\d{3})+$") && decimal.TryParse(number.Value.Replace(",", "", StringComparison.Ordinal),
                    NumberStyles.None, CultureInfo.InvariantCulture, out actual) && actual == desired);
        if (path.Equals("validUntil", StringComparison.OrdinalIgnoreCase))
            return Regex.Matches(fragment, @"(?<!\d)\d{1,4}[-/]\d{1,2}[-/]\d{1,4}(?!\d)")
                .Any(part => ValueKey(path, part.Value) == ValueKey(path, value));
        if (path.Equals("currency", StringComparison.OrdinalIgnoreCase))
            return ContainsValue(fragment, value) || (value.Equals("PEN", StringComparison.OrdinalIgnoreCase) && fragment.Contains("S/")) ||
                (value.Equals("USD", StringComparison.OrdinalIgnoreCase) && fragment.Contains("US$", StringComparison.OrdinalIgnoreCase));
        return ContainsValue(fragment, Normalize(value));
    }

    private static bool ContainsValue(string fragment, string value) =>
        Regex.IsMatch(fragment, @"(?<![\p{L}\p{N}])" + Regex.Escape(value) + @"(?![\p{L}\p{N}])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
}
