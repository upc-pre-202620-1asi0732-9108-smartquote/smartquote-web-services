namespace SmartQuote.Modules.QuotationIntake.Domain.Model.ValueObjects;

/// <summary>Offsets use UTF-16 indices in the normalized text of the persisted PDF page.</summary>
public sealed record QuotationEvidence(string DocumentSha256, int PageNumber, string Fragment, int Offset);
public sealed record QuotationEvidenceSelection(string DocumentSha256, int PageNumber, string Fragment, int? Offset = null);
public sealed record ExtractedFieldCandidate(Guid Id, string Value, QuotationEvidence Evidence);
