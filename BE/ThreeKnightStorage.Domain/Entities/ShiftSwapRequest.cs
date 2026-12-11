using System;
using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Domain.Entities;

public partial class ShiftSwapRequest
{
    public long Id { get; set; }

    public long FacilityId { get; set; }

    public long RequesterEmployeeId { get; set; }

    public long RequesterShiftId { get; set; }

    public long TargetEmployeeId { get; set; }

    public long TargetShiftId { get; set; }

    public string Status { get; set; } = ShiftSwapStatusConstants.PendingPeer;

    public string? Reason { get; set; }

    public DateTimeOffset? PeerRespondedAt { get; set; }

    public string? PeerResponseNote { get; set; }

    public long? ManagerReviewedBy { get; set; }

    public DateTimeOffset? ManagerReviewedAt { get; set; }

    public string? ManagerDecisionNote { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public virtual Facility Facility { get; set; } = null!;

    public virtual EmployeeProfile RequesterEmployee { get; set; } = null!;

    public virtual EmployeeProfile TargetEmployee { get; set; } = null!;

    public virtual StaffShift RequesterShift { get; set; } = null!;

    public virtual StaffShift TargetShift { get; set; } = null!;

    public virtual User? ManagerReviewedByNavigation { get; set; }
}
