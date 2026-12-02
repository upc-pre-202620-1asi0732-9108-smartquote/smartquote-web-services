using SmartQuote.API.Shared.Domain;
using SmartQuote.API.Shared.Domain.Model.ValueObjects;
using SmartQuote.Modules.QuotationIntake.Domain.Model.Aggregates;
using SmartQuote.Modules.QuotationIntake.Domain.Model.ValueObjects;
using Xunit;

namespace SmartQuote.Domain.Tests;

[Trait("Category", "Unit")]
public sealed class QuotationEvidenceTests
{
    [Fact, Trait("Story", "US-TB06"), Trait("Scenario", "E2")]
    public void AChoiceOnlyAppliesToTheConflictedLineAndCannotBeOverwrittenByLegacyCorrection()
    {
        var supplier = new SupplierReference("1", "Supplier", "20123456789");
        var hash = new string('c', 64);
        var quote = PoultryQuote.Create(new(Guid.NewGuid().ToString()), supplier,
            new("quote.pdf", "application/pdf", "fixture", hash));
        quote.BeginExtraction();
        var selected = new ExtractedFieldCandidate(Guid.NewGuid(), "5.2", new(hash, 2, "Finisher 5.20", 0));
        var rejected = new ExtractedFieldCandidate(Guid.NewGuid(), "5.1", new(hash, 1, "Finisher 5.10", 15));
        quote.ApplyExtraction(new(supplier, new DateOnly(2099, 1, 1), "PEN", 2,
            [new("Starter", 100, "kg", 4.2m, []), new("Finisher", 80, "kg", null, [])],
            [new("lines[1].unitPrice", "5.10", 1, 1, "Finisher 5.10", false, [selected, rejected])]));
        var field = quote.Fields.Single(field => field.HasPendingConflict);
        var reviewer = new UserId(Guid.NewGuid());
        Assert.Throws<NotFoundException>(() => quote.ResolveFieldConflict(field.Id, Guid.NewGuid(), reviewer, "Unknown candidate"));
        quote.ResolveFieldConflict(field.Id, selected.Id, reviewer, "Updated page");
        Assert.Equal(4.2m, quote.Lines.Single(l => l.LineNumber == 1).UnitPrice);
        Assert.Equal(5.2m, quote.Lines.Single(l => l.LineNumber == 2).UnitPrice);
        Assert.Throws<DomainException>(() => quote.CorrectField(field.Id, "9.99", reviewer, "Bypass selection"));
        Assert.Equal(selected.Id, field.SelectedCandidateId);
        Assert.Contains(rejected, field.Candidates!);
        Assert.Equal(selected.Evidence, Assert.Single(field.Corrections).Evidence);
    }
}
