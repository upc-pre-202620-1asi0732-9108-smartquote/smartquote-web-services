using SmartQuote.API.Shared.Domain;
using SmartQuote.API.Shared.Domain.Model.ValueObjects;
using SmartQuote.Modules.QuotationIntake.Domain.Model.Enums;
using SmartQuote.Modules.QuotationIntake.Domain.Model.ValueObjects;

namespace SmartQuote.Modules.QuotationIntake.Domain.Model.Entities;

public class ExtractedField
{
    private readonly List<FieldCorrection> _corrections = [];

    public ExtractedFieldId Id { get; private set; } = null!;
    public string FieldPath { get; private set; } = string.Empty;
    public string? OriginalValue { get; private set; }
    public string? CurrentValue { get; private set; }
    public bool IsRequired { get; private set; }
    public ConfidenceScore Confidence { get; private set; } = null!;
    public SourceReference Source { get; private set; } = null!;
    public FieldResolutionStatus Status { get; private set; }
    public IReadOnlyList<ExtractedFieldCandidate>? Candidates { get; private set; }
    public Guid? SelectedCandidateId { get; private set; }
    public bool HasPendingConflict => Candidates is { Count: > 1 } && SelectedCandidateId is null;

    public IReadOnlyList<FieldCorrection> Corrections => _corrections.AsReadOnly();

    private ExtractedField() { }

    private ExtractedField(
        ExtractedFieldId id,
        string fieldPath,
        string? value,
        bool isRequired,
        ConfidenceScore confidence,
        SourceReference source,
        FieldResolutionStatus status)
    {
        Id = id;
        FieldPath = fieldPath;
        OriginalValue = value;
        CurrentValue = value;
        IsRequired = isRequired;
        Confidence = confidence;
        Source = source;
        Status = status;
    }

    public static ExtractedField Create(
        string fieldPath,
        string? value,
        bool isRequired,
        ConfidenceScore confidence,
        SourceReference source,
        bool isResolvedByAgent, IReadOnlyList<ExtractedFieldCandidate>? candidates = null)
    {
        if (string.IsNullOrWhiteSpace(fieldPath))
            throw new DomainException("Extracted field path is required.");

        var status = string.IsNullOrWhiteSpace(value) || !isResolvedByAgent
            ? FieldResolutionStatus.Unresolved
            : FieldResolutionStatus.Resolved;

        var field = new ExtractedField(new ExtractedFieldId(Guid.NewGuid()), fieldPath, value, isRequired, confidence, source, status);
        if (candidates is { Count: > 1 })
        {
            field.Candidates = candidates.ToArray();
            field.Status = FieldResolutionStatus.Unresolved;
            field.CurrentValue = null;
        }
        return field;
    }

    public void MarkUnresolved() => Status = FieldResolutionStatus.Unresolved;

    public void Confirm()
    {
        if (Status == FieldResolutionStatus.Unresolved)
            throw new DomainException($"Field '{FieldPath}' cannot be confirmed while unresolved.");

        Status = FieldResolutionStatus.Confirmed;
    }

    public void Correct(string value, UserId author, string reason, QuotationEvidence? evidence = null)
    {
        if (HasPendingConflict) throw new DomainException("Choose a documented candidate to resolve this conflict.");
        RecordCorrection(value, author, reason, evidence);
    }

    internal void Resolve(ExtractedFieldCandidate candidate, UserId author, string reason)
    {
        if (!HasPendingConflict || !Candidates!.Contains(candidate))
            throw new DomainException("The selected candidate is not part of a pending conflict.");
        RecordCorrection(candidate.Value, author, reason, candidate.Evidence);
        SelectedCandidateId = candidate.Id;
    }

    private void RecordCorrection(string value, UserId author, string reason, QuotationEvidence? evidence)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new DomainException("Corrected value is required.");

        if (string.IsNullOrWhiteSpace(reason))
            throw new DomainException("Correction reason is required.");

        _corrections.Add(FieldCorrection.Create(CurrentValue ?? OriginalValue ?? string.Empty, value, author, reason, evidence));
        CurrentValue = value;
        Status = FieldResolutionStatus.Corrected;
    }
}
