namespace ThreeKnightStorage.Domain.Constants;

public static class RateChangeRequestConstants
{
    public const string Pending = "pending";
    public const string Approved = "approved";
    public const string Rejected = "rejected";
    public const string Cancelled = "cancelled";

    public const int StatusMaxLength = 32;
    public const int DefaultMinReasonLength = 10;
    public const int DefaultMaxReasonLength = 1000;
    public const int DefaultMinReviewNoteLength = 5;
    public const int DefaultMaxReviewNoteLength = 1000;

    public const string AuditActionApprove = "approve";
    public const string AuditActionReject = "reject";
    public const string AuditActionCancel = "cancel";

    public static readonly string[] AllowedStatuses =
    [
        Pending,
        Approved,
        Rejected,
        Cancelled
    ];
}
