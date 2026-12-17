using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;

namespace ThreeKnightStorage.Domain.Entities;

public partial class FacilityRateChangeRequest
{
    public long Id { get; set; }

    public long FacilityId { get; set; }

    public long UnitTypeId { get; set; }

    public long? TargetRateId { get; set; }

    public decimal? CurrentMonthlyRate { get; set; }

    public decimal? CurrentDepositAmount { get; set; }

    public decimal? CurrentBookingFee { get; set; }

    public decimal ProposedMonthlyRate { get; set; }

    public decimal ProposedDepositAmount { get; set; }

    public decimal ProposedBookingFee { get; set; }

    public DateOnly ValidFrom { get; set; }

    public DateOnly? ValidTo { get; set; }

    public string Reason { get; set; } = string.Empty;

    public string Status { get; set; } = RateChangeRequestConstants.Pending;

    public long RequestedBy { get; set; }

    public long? ReviewedBy { get; set; }

    public DateTimeOffset? ReviewedAt { get; set; }

    public string? ReviewNote { get; set; }

    public long? AppliedRateId { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public virtual Facility Facility { get; set; } = null!;

    public virtual UnitType UnitType { get; set; } = null!;

    public virtual FacilityRate? TargetRate { get; set; }

    public virtual FacilityRate? AppliedRate { get; set; }

    public virtual User RequestedByNavigation { get; set; } = null!;

    public virtual User? ReviewedByNavigation { get; set; }

    public bool IsPending =>
        string.Equals(Status, RateChangeRequestConstants.Pending, StringComparison.OrdinalIgnoreCase);

    public void Approve(long reviewerUserId, long appliedRateId, string? reviewNote, DateTimeOffset utcNow)
    {
        EnsurePending();
        Status = RateChangeRequestConstants.Approved;
        ReviewedBy = reviewerUserId;
        ReviewedAt = utcNow;
        ReviewNote = string.IsNullOrWhiteSpace(reviewNote) ? null : reviewNote.Trim();
        AppliedRateId = appliedRateId;
        UpdatedAt = utcNow;
    }

    public void Reject(long reviewerUserId, string reviewNote, DateTimeOffset utcNow)
    {
        EnsurePending();
        Status = RateChangeRequestConstants.Rejected;
        ReviewedBy = reviewerUserId;
        ReviewedAt = utcNow;
        ReviewNote = reviewNote.Trim();
        UpdatedAt = utcNow;
    }

    public void Cancel(DateTimeOffset utcNow, string? cancelNote = null)
    {
        EnsurePending();
        Status = RateChangeRequestConstants.Cancelled;
        if (!string.IsNullOrWhiteSpace(cancelNote))
        {
            ReviewNote = cancelNote.Trim();
        }
        UpdatedAt = utcNow;
    }

    private void EnsurePending()
    {
        if (!IsPending)
        {
            throw AppException.FromError(OperationsErrors.RateChangeRequestNotPending);
        }
    }
}
