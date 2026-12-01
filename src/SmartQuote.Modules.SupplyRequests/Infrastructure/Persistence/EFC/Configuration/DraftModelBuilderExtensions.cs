using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartQuote.API.SupplyRequests.Domain.Model.Aggregates;
using SmartQuote.API.SupplyRequests.Domain.Model.ValueObjects;

namespace SmartQuote.API.SupplyRequests.Infrastructure.Persistence.EFC.Configuration;

internal static class DraftModelBuilderExtensions
{
    private static readonly JsonSerializerOptions DraftJson = new(JsonSerializerDefaults.Web);

    public static void ApplyDraftConfiguration(this ModelBuilder builder)
    {
        builder.Entity<PurchaseRequestDraft>(entity =>
        {
            entity.ToTable("purchase_request_drafts", "supply_requests");
            entity.HasKey(draft => draft.Id);
            entity.Property(draft => draft.Id).ValueGeneratedNever();
            entity.Property(draft => draft.Content).HasColumnName("content_v1").HasColumnType("jsonb")
                .HasConversion(value => JsonSerializer.Serialize(value, DraftJson),
                    json => JsonSerializer.Deserialize<DraftContent>(json, DraftJson)!).IsRequired();
            entity.Property(draft => draft.Version).IsConcurrencyToken();
            entity.HasIndex(draft => draft.RecurringRequestId).IsUnique();
            entity.HasIndex(draft => draft.SubmittedRequestId).IsUnique();
            entity.HasIndex(draft => new { draft.OwnerId, draft.UpdatedAt });
        });
    }
}
