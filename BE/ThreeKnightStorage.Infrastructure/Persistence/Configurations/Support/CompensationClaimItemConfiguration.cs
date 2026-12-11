using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;

namespace ThreeKnightStorage.Infrastructure.Persistence.Configurations.Support;

public sealed class CompensationClaimItemConfiguration : IEntityTypeConfiguration<CompensationClaimItem>
{
    public void Configure(EntityTypeBuilder<CompensationClaimItem> entity)
    {
        entity.HasKey(e => e.Id);
        entity.ToTable("compensation_claim_items", "core", tb =>
        {
            tb.HasCheckConstraint(
                "CK_compensation_claim_items_source",
                "[item_source] IN ('stored_item', 'claim_only')");
            tb.HasCheckConstraint(
                "CK_compensation_claim_items_quantity",
                "[quantity_claimed] > 0");
            tb.HasCheckConstraint(
                "CK_compensation_claim_items_verification_status",
                "[verification_status_snapshot] IN ('unverified', 'verified')");
            tb.HasCheckConstraint(
                "CK_compensation_claim_items_amounts",
                "([declared_estimated_value_snapshot] IS NULL OR [declared_estimated_value_snapshot] >= 0) AND ([requested_item_amount] IS NULL OR [requested_item_amount] >= 0)");
        });

        entity.HasIndex(e => e.ClaimId, "IX_compensation_claim_items_claim_id");
        entity.HasIndex(e => e.StoredItemId, "IX_compensation_claim_items_stored_item_id")
            .HasFilter("[stored_item_id] IS NOT NULL");

        entity.Property(e => e.Id).HasColumnName("id");
        entity.Property(e => e.ClaimId).HasColumnName("claim_id");
        entity.Property(e => e.StoredItemId).HasColumnName("stored_item_id");
        entity.Property(e => e.ItemSource).HasMaxLength(30).HasColumnName("item_source");
        entity.Property(e => e.ItemNameSnapshot).HasMaxLength(CompensationClaimRulesConstants.MaxItemNameLength).HasColumnName("item_name_snapshot");
        entity.Property(e => e.CategorySnapshot).HasMaxLength(CompensationClaimRulesConstants.MaxCategoryLength).HasColumnName("category_snapshot");
        entity.Property(e => e.QuantityClaimed).HasDefaultValue(1).HasColumnName("quantity_claimed");
        entity.Property(e => e.VerificationStatusSnapshot)
            .HasMaxLength(50)
            .HasDefaultValue(StoredItemVerificationStatusConstants.Unverified)
            .HasColumnName("verification_status_snapshot");
        entity.Property(e => e.DeclarationSourceSnapshot)
            .HasMaxLength(50)
            .HasDefaultValue(StoredItemDeclarationSourceConstants.CustomerDeclared)
            .HasColumnName("declaration_source_snapshot");
        entity.Property(e => e.DeclaredEstimatedValueSnapshot).HasColumnType("numeric(14, 2)").HasColumnName("declared_estimated_value_snapshot");
        entity.Property(e => e.DamageDescription).HasMaxLength(CompensationClaimRulesConstants.MaxNoteLength).HasColumnName("damage_description");
        entity.Property(e => e.RequestedItemAmount).HasColumnType("numeric(14, 2)").HasColumnName("requested_item_amount");
        entity.Property(e => e.CreatedAt).HasDefaultValueSql("(sysutcdatetime())").HasColumnName("created_at");

        entity.HasOne(d => d.Claim)
            .WithMany(p => p.Items)
            .HasForeignKey(d => d.ClaimId)
            .OnDelete(DeleteBehavior.NoAction);

        entity.HasOne(d => d.StoredItem)
            .WithMany()
            .HasForeignKey(d => d.StoredItemId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
