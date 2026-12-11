using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;

namespace ThreeKnightStorage.Infrastructure.Persistence.Configurations.ReservationLease;

public sealed class StoredItemConfiguration : IEntityTypeConfiguration<StoredItem>
{
    public void Configure(EntityTypeBuilder<StoredItem> entity)
    {
        entity.HasKey(e => e.Id);
        entity.ToTable("stored_items", "core", tb =>
        {
            tb.HasCheckConstraint("CK_stored_items_quantity", "[quantity] > 0");
            tb.HasCheckConstraint("CK_stored_items_estimated_value", "[estimated_value] IS NULL OR [estimated_value] >= 0");
            tb.HasCheckConstraint(
                "CK_stored_items_verification_status",
                $"[verification_status] IN ('{StoredItemVerificationStatusConstants.Unverified}', '{StoredItemVerificationStatusConstants.Verified}')");
        });

        entity.HasIndex(e => new { e.AgreementId, e.Category }, "stored_items_agreement_id_idx");
        entity.HasIndex(e => new { e.AgreementId, e.VerificationStatus }, "stored_items_agreement_verification_idx");

        entity.Property(e => e.Id).HasColumnName("id");
        entity.Property(e => e.AgreementId).HasColumnName("agreement_id");
        entity.Property(e => e.ItemName).HasMaxLength(255).HasColumnName("item_name");
        entity.Property(e => e.Category).HasMaxLength(100).IsRequired(false).HasColumnName("category");
        entity.Property(e => e.Description).HasColumnName("description");
        entity.Property(e => e.Quantity).HasDefaultValue(1).HasColumnName("quantity");
        entity.Property(e => e.EstimatedValue).HasColumnType("numeric(14, 2)").HasColumnName("estimated_value");
        entity.Property(e => e.RiskClassification).HasMaxLength(50).HasDefaultValue(ItemRiskClassificationConstants.Standard).HasColumnName("risk_classification");
        entity.Property(e => e.PhotoUrl).HasMaxLength(500).HasColumnName("photo_url");
        entity.Property(e => e.LocationNote).HasMaxLength(255).HasColumnName("location_note");
        entity.Property(e => e.DeclarationSource).HasMaxLength(50).HasDefaultValue(StoredItemDeclarationSourceConstants.CustomerDeclared).HasColumnName("declaration_source");
        entity.Property(e => e.VerificationStatus).HasMaxLength(50).HasDefaultValue(StoredItemVerificationStatusConstants.Unverified).HasColumnName("verification_status");
        entity.Property(e => e.VerifiedBy).HasColumnName("verified_by");
        entity.Property(e => e.VerifiedAt).HasColumnName("verified_at");
        entity.Property(e => e.VerificationNote).HasMaxLength(500).HasColumnName("verification_note");
        entity.Property(e => e.VerifiedInspectionId).HasColumnName("verified_inspection_id");
        entity.Property(e => e.DeclaredAt).HasDefaultValueSql("(sysutcdatetime())").HasColumnName("declared_at");
        entity.Property(e => e.UpdatedAt).HasDefaultValueSql("(sysutcdatetime())").HasColumnName("updated_at");

        entity.HasOne(d => d.RentalAgreement)
            .WithMany(p => p.StoredItems)
            .HasForeignKey(d => d.AgreementId)
            .OnDelete(DeleteBehavior.Cascade);

        entity.HasOne(d => d.VerifiedByNavigation)
            .WithMany()
            .HasForeignKey(d => d.VerifiedBy)
            .OnDelete(DeleteBehavior.NoAction);

        entity.HasOne(d => d.VerifiedInspection)
            .WithMany()
            .HasForeignKey(d => d.VerifiedInspectionId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
