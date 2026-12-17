using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;

namespace ThreeKnightStorage.Infrastructure.Persistence.Configurations.Pricing;

public sealed class FacilityRateChangeRequestConfiguration : IEntityTypeConfiguration<FacilityRateChangeRequest>
{
    public void Configure(EntityTypeBuilder<FacilityRateChangeRequest> entity)
    {
        entity.HasKey(e => e.Id);
        entity.ToTable("facility_rate_change_requests", "core", tb =>
        {
            tb.HasCheckConstraint(
                "CK_facility_rate_change_requests_status",
                "[status] IN (N'pending', N'approved', N'rejected', N'cancelled')");
            tb.HasCheckConstraint(
                "CK_facility_rate_change_requests_amounts",
                "[proposed_monthly_rate] >= 0 AND [proposed_deposit_amount] >= 0 AND [proposed_booking_fee] >= 0");
            tb.HasCheckConstraint(
                "CK_facility_rate_change_requests_dates",
                "[valid_to] IS NULL OR [valid_to] > [valid_from]");
        });

        entity.HasIndex(e => new { e.FacilityId, e.Status, e.CreatedAt }, "facility_rate_change_requests_facility_status_idx");
        entity.HasIndex(e => new { e.Status, e.CreatedAt }, "facility_rate_change_requests_status_created_idx");
        entity.HasIndex(e => new { e.FacilityId, e.UnitTypeId }, "UX_facility_rate_change_requests_pending_unit_type")
            .IsUnique()
            .HasFilter("([status] = N'pending')");

        entity.Property(e => e.Id).HasColumnName("id");
        entity.Property(e => e.FacilityId).HasColumnName("facility_id");
        entity.Property(e => e.UnitTypeId).HasColumnName("unit_type_id");
        entity.Property(e => e.TargetRateId).HasColumnName("target_rate_id");
        entity.Property(e => e.CurrentMonthlyRate).HasColumnType("numeric(14, 2)").HasColumnName("current_monthly_rate");
        entity.Property(e => e.CurrentDepositAmount).HasColumnType("numeric(14, 2)").HasColumnName("current_deposit_amount");
        entity.Property(e => e.CurrentBookingFee).HasColumnType("numeric(14, 2)").HasColumnName("current_booking_fee");
        entity.Property(e => e.ProposedMonthlyRate).HasColumnType("numeric(14, 2)").HasColumnName("proposed_monthly_rate");
        entity.Property(e => e.ProposedDepositAmount).HasColumnType("numeric(14, 2)").HasColumnName("proposed_deposit_amount");
        entity.Property(e => e.ProposedBookingFee).HasColumnType("numeric(14, 2)").HasColumnName("proposed_booking_fee");
        entity.Property(e => e.ValidFrom).HasColumnName("valid_from");
        entity.Property(e => e.ValidTo).HasColumnName("valid_to");
        entity.Property(e => e.Reason)
            .HasMaxLength(RateChangeRequestConstants.DefaultMaxReasonLength)
            .HasColumnName("reason");
        entity.Property(e => e.Status)
            .HasMaxLength(RateChangeRequestConstants.StatusMaxLength)
            .HasDefaultValue(RateChangeRequestConstants.Pending)
            .HasColumnName("status");
        entity.Property(e => e.RequestedBy).HasColumnName("requested_by");
        entity.Property(e => e.ReviewedBy).HasColumnName("reviewed_by");
        entity.Property(e => e.ReviewedAt).HasColumnName("reviewed_at");
        entity.Property(e => e.ReviewNote)
            .HasMaxLength(RateChangeRequestConstants.DefaultMaxReviewNoteLength)
            .HasColumnName("review_note");
        entity.Property(e => e.AppliedRateId).HasColumnName("applied_rate_id");
        entity.Property(e => e.CreatedAt).HasDefaultValueSql("(sysutcdatetime())").HasColumnName("created_at");
        entity.Property(e => e.UpdatedAt).HasDefaultValueSql("(sysutcdatetime())").HasColumnName("updated_at");

        entity.HasOne(d => d.Facility)
            .WithMany()
            .HasForeignKey(d => d.FacilityId)
            .OnDelete(DeleteBehavior.ClientSetNull)
            .HasConstraintName("FK_facility_rate_change_requests_facility");

        entity.HasOne(d => d.UnitType)
            .WithMany()
            .HasForeignKey(d => d.UnitTypeId)
            .OnDelete(DeleteBehavior.ClientSetNull)
            .HasConstraintName("FK_facility_rate_change_requests_unit_type");

        entity.HasOne(d => d.TargetRate)
            .WithMany()
            .HasForeignKey(d => d.TargetRateId)
            .OnDelete(DeleteBehavior.ClientSetNull)
            .HasConstraintName("FK_facility_rate_change_requests_target_rate");

        entity.HasOne(d => d.AppliedRate)
            .WithMany()
            .HasForeignKey(d => d.AppliedRateId)
            .OnDelete(DeleteBehavior.ClientSetNull)
            .HasConstraintName("FK_facility_rate_change_requests_applied_rate");

        entity.HasOne(d => d.RequestedByNavigation)
            .WithMany()
            .HasForeignKey(d => d.RequestedBy)
            .OnDelete(DeleteBehavior.ClientSetNull)
            .HasConstraintName("FK_facility_rate_change_requests_requested_by");

        entity.HasOne(d => d.ReviewedByNavigation)
            .WithMany()
            .HasForeignKey(d => d.ReviewedBy)
            .OnDelete(DeleteBehavior.ClientSetNull)
            .HasConstraintName("FK_facility_rate_change_requests_reviewed_by");
    }
}
