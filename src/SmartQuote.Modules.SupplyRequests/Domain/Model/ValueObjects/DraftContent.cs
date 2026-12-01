using System.Globalization;
using SmartQuote.API.Shared.Domain;
using SmartQuote.API.SupplyRequests.Domain.Model.Aggregates;
using SmartQuote.API.SupplyRequests.Domain.Model.Commands;
using SmartQuote.API.SupplyRequests.Domain.Model.Enums;

namespace SmartQuote.API.SupplyRequests.Domain.Model.ValueObjects;

public sealed record DraftRequirement(string? Name, string? Operator, string? ExpectedValue, string? UnitOfMeasure, bool? IsMandatory);
public sealed record DraftItem(string? Description, decimal? Quantity, string? UnitOfMeasure, IReadOnlyList<DraftRequirement?>? Requirements);

public sealed record DraftContent(DateOnly? RequiredDate, string? Priority, IReadOnlyList<DraftItem?>? Items)
{
    public static DraftContent From(PurchaseRequest request) => new(request.RequiredDate, request.Priority.ToString(),
        request.Items.Select(item => new DraftItem(item.Description, item.Quantity, item.UnitOfMeasure,
            item.Requirements.Select(r => new DraftRequirement(r.Name, r.Operator.ToString(), r.ExpectedValue,
                r.UnitOfMeasure, r.IsMandatory)).ToArray())).ToArray());

    public void EnsureValidDraft() => EnsureValid(null);

    public RegisterPurchaseRequestCommand ToSubmission(DateOnly today)
    {
        EnsureValid(today);
        return new(RequiredDate!.Value, Enum.Parse<RequestPriority>(Priority!, true),
            Items!.Select(i => new RequestedItemData(i!.Description!, i.Quantity!.Value, i.UnitOfMeasure!,
                i.Requirements!.Select(r => new TechnicalRequirementData(r!.Name!, Enum.Parse<ComparisonOperator>(r.Operator!, true),
                    r.ExpectedValue!, r.UnitOfMeasure ?? "", r.IsMandatory!.Value)).ToArray())).ToArray());
    }

    private void EnsureValid(DateOnly? today)
    {
        var submitting = today.HasValue;
        var errors = new Dictionary<string, string[]>();
        void Error(string path, string message) => errors[path] = [message];
        void Text(string path, string? value, int max, bool required)
        {
            if (required && string.IsNullOrWhiteSpace(value)) Error(path, "This field is required.");
            else if (value?.Length > max) Error(path, $"Maximum length is {max}.");
        }
        void Choice<T>(string path, string? value) where T : struct, Enum
        {
            Text(path, value, 30, submitting);
            if (!string.IsNullOrWhiteSpace(value) && !Enum.GetNames<T>().Contains(value, StringComparer.OrdinalIgnoreCase))
                Error(path, "The selected value is invalid.");
        }

        if (submitting && (!RequiredDate.HasValue || RequiredDate < today))
            Error("requiredDate", "Enter a required date on or after the submission date.");
        Choice<RequestPriority>("priority", Priority);
        if (submitting && Items?.Count is null or 0) Error("items", "Add at least one item.");
        if (Items?.Count > 100) Error("items", "A draft supports at most 100 items.");
        for (var i = 0; i < Math.Min(Items?.Count ?? 0, 100); i++)
        {
            var path = $"items[{i}]";
            if (Items![i] is not { } item)
            {
                Error(path, "An item must be an object.");
                continue;
            }
            Text(path + ".description", item.Description, 250, submitting);
            Text(path + ".unitOfMeasure", item.UnitOfMeasure, 30, submitting);
            if (item.Quantity is { } quantity && (quantity <= 0 || quantity >= 100_000_000_000_000m ||
                decimal.Round(quantity, 4) != quantity))
                Error(path + ".quantity", "Quantity must be positive and fit numeric(18,4).");
            else if (submitting && !item.Quantity.HasValue) Error(path + ".quantity", "Quantity is required.");
            var requirements = item.Requirements ?? [];
            if (submitting && !requirements.Any(r => r?.IsMandatory == true))
                Error(path + ".requirements", "Add at least one mandatory technical requirement.");
            if (requirements.Count > 100) Error(path + ".requirements", "An item supports at most 100 requirements.");
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var j = 0; j < Math.Min(requirements.Count, 100); j++)
            {
                var field = path + $".requirements[{j}]";
                if (requirements[j] is not { } requirement)
                {
                    Error(field, "A requirement must be an object.");
                    continue;
                }
                Text(field + ".name", requirement.Name, 150, submitting);
                if (!string.IsNullOrWhiteSpace(requirement.Name) && !names.Add(requirement.Name.Trim()))
                    Error(field + ".name", "The requirement name is duplicated.");
                Choice<ComparisonOperator>(field + ".operator", requirement.Operator);
                Text(field + ".expectedValue", requirement.ExpectedValue, 250, submitting);
                var numeric = Enum.TryParse<ComparisonOperator>(requirement.Operator, true, out var op) &&
                    op is ComparisonOperator.GreaterThanOrEqual or ComparisonOperator.LessThanOrEqual;
                Text(field + ".unitOfMeasure", requirement.UnitOfMeasure, 30, submitting && numeric);
                if (numeric && !string.IsNullOrWhiteSpace(requirement.ExpectedValue) &&
                    !decimal.TryParse(requirement.ExpectedValue, NumberStyles.Number, CultureInfo.InvariantCulture, out _))
                    Error(field + ".expectedValue", "A numeric comparison needs a numeric value.");
                if (submitting && requirement.IsMandatory is null) Error(field + ".isMandatory", "Specify whether this requirement is mandatory.");
            }
        }
        if (errors.Count != 0) throw new DraftValidationException(errors);
    }
}

public sealed class DraftValidationException(Dictionary<string, string[]> errors)
    : DomainException("One or more draft fields are invalid or incomplete.")
{
    public Dictionary<string, string[]> Errors { get; } = errors;
}
