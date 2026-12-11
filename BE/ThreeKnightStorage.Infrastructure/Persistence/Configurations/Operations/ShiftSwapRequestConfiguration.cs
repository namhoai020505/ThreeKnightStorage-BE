using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;

namespace ThreeKnightStorage.Infrastructure.Persistence.Configurations.Operations;

public sealed class ShiftSwapRequestConfiguration : IEntityTypeConfiguration<ShiftSwapRequest>
{
    public void Configure(EntityTypeBuilder<ShiftSwapRequest> entity)
    {
        entity.HasKey(e => e.Id);
        entity.ToTable("shift_swap_requests", "core", tb =>
        {
            tb.HasCheckConstraint(
                "CK_shift_swap_requests_status",
                "[status] IN ('pending_peer', 'peer_accepted', 'peer_rejected', 'manager_approved', 'manager_rejected', 'cancelled')");
            tb.HasCheckConstraint(
                "CK_shift_swap_requests_distinct_employees",
                "[requester_employee_id] <> [target_employee_id]");
            tb.HasCheckConstraint(
                "CK_shift_swap_requests_distinct_shifts",
                "[requester_shift_id] <> [target_shift_id]");
        });

        entity.HasIndex(e => new { e.FacilityId, e.Status, e.CreatedAt }, "shift_swap_requests_facility_status_idx")
            .IsDescending(false, false, true);
        entity.HasIndex(e => new { e.RequesterEmployeeId, e.Status }, "shift_swap_requests_requester_status_idx");
        entity.HasIndex(e => new { e.TargetEmployeeId, e.Status }, "shift_swap_requests_target_status_idx");

        entity.Property(e => e.Id).HasColumnName("id");
        entity.Property(e => e.FacilityId).HasColumnName("facility_id");
        entity.Property(e => e.RequesterEmployeeId).HasColumnName("requester_employee_id");
        entity.Property(e => e.RequesterShiftId).HasColumnName("requester_shift_id");
        entity.Property(e => e.TargetEmployeeId).HasColumnName("target_employee_id");
        entity.Property(e => e.TargetShiftId).HasColumnName("target_shift_id");
        entity.Property(e => e.Status)
            .HasMaxLength(50)
            .HasDefaultValue(ShiftSwapStatusConstants.PendingPeer)
            .HasColumnName("status");
        entity.Property(e => e.Reason).HasMaxLength(500).HasColumnName("reason");
        entity.Property(e => e.PeerRespondedAt).HasColumnName("peer_responded_at");
        entity.Property(e => e.PeerResponseNote).HasMaxLength(500).HasColumnName("peer_response_note");
        entity.Property(e => e.ManagerReviewedBy).HasColumnName("manager_reviewed_by");
        entity.Property(e => e.ManagerReviewedAt).HasColumnName("manager_reviewed_at");
        entity.Property(e => e.ManagerDecisionNote).HasMaxLength(500).HasColumnName("manager_decision_note");
        entity.Property(e => e.CreatedAt).HasDefaultValueSql("(sysutcdatetime())").HasColumnName("created_at");
        entity.Property(e => e.UpdatedAt).HasDefaultValueSql("(sysutcdatetime())").HasColumnName("updated_at");

        entity.HasOne(d => d.Facility)
            .WithMany()
            .HasForeignKey(d => d.FacilityId)
            .OnDelete(DeleteBehavior.NoAction);

        entity.HasOne(d => d.RequesterEmployee)
            .WithMany()
            .HasForeignKey(d => d.RequesterEmployeeId)
            .OnDelete(DeleteBehavior.NoAction);

        entity.HasOne(d => d.TargetEmployee)
            .WithMany()
            .HasForeignKey(d => d.TargetEmployeeId)
            .OnDelete(DeleteBehavior.NoAction);

        entity.HasOne(d => d.RequesterShift)
            .WithMany()
            .HasForeignKey(d => d.RequesterShiftId)
            .OnDelete(DeleteBehavior.NoAction);

        entity.HasOne(d => d.TargetShift)
            .WithMany()
            .HasForeignKey(d => d.TargetShiftId)
            .OnDelete(DeleteBehavior.NoAction);

        entity.HasOne(d => d.ManagerReviewedByNavigation)
            .WithMany()
            .HasForeignKey(d => d.ManagerReviewedBy)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
