using SmartQuote.Modules.QuotationIntake.Domain.Model.ValueObjects;

namespace SmartQuote.Modules.QuotationIntake.Interfaces.REST.Resource;

public record CorrectFieldResource(string Value, string Reason, long ExpectedVersion, QuotationEvidenceSelection? Evidence = null);
public record ResolveFieldConflictResource(Guid CandidateId, string Reason, long ExpectedVersion);
