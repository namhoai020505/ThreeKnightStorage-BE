using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;

namespace ThreeKnightStorage.Infrastructure.Persistence.Configurations.Support;

public sealed class CompensationClaimEvidenceConfiguration : IEntityTypeConfiguration<CompensationClaimEvidence>
{
    public void Configure(EntityTypeBuilder<CompensationClaimEvidence> entity)
    {
        entity.HasKey(e => e.Id);
        entity.ToTable("compensation_claim_evidences", "core", tb =>
        {
            tb.HasCheckConstraint(
                "CK_compensation_claim_evidences_doc_type",
                "[document_type] IN ('incident_report', 'photo', 'video', 'receipt', 'purchase_invoice', 'inspection_record', 'offset_consent_proof', 'payout_proof', 'other')");
            tb.HasCheckConstraint(
                "CK_compensation_claim_evidences_file_size",
                "[file_size_bytes] IS NULL OR [file_size_bytes] > 0");
            tb.HasCheckConstraint(
                "CK_compensation_claim_evidences_non_empty",
                "LTRIM(RTRIM([title])) <> '' AND LTRIM(RTRIM([file_name])) <> '' AND LTRIM(RTRIM([mime_type])) <> '' AND LTRIM(RTRIM([object_url])) <> ''");
        });

        entity.HasIndex(e => new { e.ClaimId, e.CreatedAt }, "IX_compensation_claim_evidences_claim_created");
        entity.HasIndex(e => e.UploadedBy, "IX_compensation_claim_evidences_uploaded_by");

        entity.Property(e => e.Id).HasColumnName("id");
        entity.Property(e => e.ClaimId).HasColumnName("claim_id");
        entity.Property(e => e.UploadedBy).HasColumnName("uploaded_by");
        entity.Property(e => e.UploadedByRole).HasMaxLength(60).HasColumnName("uploaded_by_role");
        entity.Property(e => e.DocumentType).HasMaxLength(40).HasColumnName("document_type");
        entity.Property(e => e.Title).HasMaxLength(CompensationClaimRulesConstants.MaxTitleLength).HasColumnName("title");
        entity.Property(e => e.Description).HasMaxLength(CompensationClaimRulesConstants.MaxNoteLength).HasColumnName("description");
        entity.Property(e => e.FileName).HasMaxLength(CompensationClaimRulesConstants.MaxFileNameLength).HasColumnName("file_name");
        entity.Property(e => e.MimeType).HasMaxLength(CompensationClaimRulesConstants.MaxMimeTypeLength).HasColumnName("mime_type");
        entity.Property(e => e.FileSizeBytes).HasColumnName("file_size_bytes");
        entity.Property(e => e.ObjectUrl).HasMaxLength(CompensationClaimRulesConstants.MaxUrlLength).HasColumnName("object_url");
        entity.Property(e => e.Sha256).HasMaxLength(CompensationClaimRulesConstants.MaxSha256Length).HasColumnName("sha256");
        entity.Property(e => e.CreatedAt).HasDefaultValueSql("(sysutcdatetime())").HasColumnName("created_at");

        entity.HasOne(d => d.Claim)
            .WithMany(p => p.Evidences)
            .HasForeignKey(d => d.ClaimId)
            .OnDelete(DeleteBehavior.NoAction);

        entity.HasOne(d => d.UploadedByNavigation)
            .WithMany()
            .HasForeignKey(d => d.UploadedBy)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
