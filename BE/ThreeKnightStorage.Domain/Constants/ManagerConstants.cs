namespace ThreeKnightStorage.Domain.Constants;

public static class ManagerConstants
{
    public const string ManagerOrAdmin = "facility_manager,system_administrator,business_operations_manager,manager,admin";

    public const string DefaultMapMetadata = "{}";
    public const string DefaultActionDetails = "{}";
    public const string DefaultInvoicePrefix = "INV-CHG-";
    public const int DefaultInvoiceDueDays = 3;
    public const int DelinquencyThresholdDays = 30;
}

public static class StorageUnitValidationConstants
{
    public const decimal DefaultMinDimensionMeters = 0.5m;
    public const decimal DefaultMaxDimensionMeters = 50m;
    public const decimal DefaultMinHeightMeters = 0.5m;
    public const decimal DefaultMaxHeightMeters = 15m;
    public const decimal DefaultAreaConsistencyToleranceM2 = 0.05m;
    public const decimal DefaultMaxMonthlyRate = 500_000_000m;

    public const int DefaultMaxUnitCodeLength = 50;
    public const int DefaultMaxLabelLength = 50;
    public const int DefaultMaxCategoryLength = 100;
    public const int DefaultMaxNotesLength = 255;
    public const int DefaultMaxImageUrlLength = 1000;
    public const int MinCategoryLength = 3;
    public const int MinDistinctCategoryChars = 3;

    public const decimal DefaultMaxMapCoordinate = 10_000m;
    public const decimal DefaultMaxMapUnitDimension = 2_000m;
    public const decimal MinRotationDegrees = 0m;
    public const decimal MaxRotationDegreesExclusive = 360m;

    public const string DefaultManagerStatusChangeReason = "Cập nhật trạng thái bởi Quản lý cơ sở";
}

public static class StaffShiftStatusConstants
{
    public const string Planned = "planned";
    public const string Open = "open";
    public const string Completed = "completed";
    public const string Cancelled = "cancelled";

    public static readonly string[] All = { Planned, Open, Completed, Cancelled };
}

public static class DutyRoleConstants
{
    public const string Staff = "staff";
    public const string ShiftLead = "shift_lead";
    public const string ManagerOnCall = "manager_on_call";

    public static readonly string[] All = { Staff, ShiftLead, ManagerOnCall };
}

public static class ShiftAssignmentStatusConstants
{
    public const string Scheduled = "scheduled";
    public const string CheckedIn = "checked_in";
    public const string CheckedOut = "checked_out";
    public const string Absent = "absent";

    public static readonly string[] All = { Scheduled, CheckedIn, CheckedOut, Absent };
}

public static class StaffTaskTypeConstants
{
    public const string CheckIn = "check_in";
    public const string CheckOut = "check_out";
    public const string Inspection = "inspection";
    public const string Maintenance = "maintenance";
    public const string Support = "support";
    public const string Other = "other";

    public static readonly string[] All = { CheckIn, CheckOut, Inspection, Maintenance, Support, Other };
}

public static class StaffTaskStatusConstants
{
    public const string Todo = "todo";
    public const string InProgress = "in_progress";
    public const string Blocked = "blocked";
    public const string Done = "done";
    public const string Cancelled = "cancelled";

    public static readonly string[] All = { Todo, InProgress, Blocked, Done, Cancelled };
}

public static class DelinquencyCaseStatusConstants
{
    public const string Grace = "grace";
    public const string Delinquent = "delinquent";
    public const string Cured = "cured";
    public const string Waived = "waived";
    public const string TerminationStarted = "termination_started";

    public static readonly string[] All = { Grace, Delinquent, Cured, Waived, TerminationStarted };
}

public static class DelinquencyActionTypeConstants
{
    public const string ReminderSent = "reminder_sent";
    public const string LateFeeAdded = "late_fee_added";
    public const string CredentialSuspended = "credential_suspended";
    public const string CustomerContacted = "customer_contacted";
    public const string PaymentPlan = "payment_plan";
    public const string Waived = "waived";
    public const string TerminationStarted = "termination_started";
    public const string Note = "note";

    public static readonly string[] All = 
    { 
        ReminderSent, LateFeeAdded, CredentialSuspended, 
        CustomerContacted, PaymentPlan, Waived, TerminationStarted, Note 
    };
}

public static class ApprovalDecisionConstants
{
    public const string Approved = "approved";
    public const string Rejected = "rejected";

    public static readonly string[] All = { Approved, Rejected };
}

public static class RefundStatusConstants
{
    public const string Requested = "requested";
    public const string Pending = "pending";
    public const string Approved = "approved";
    public const string Rejected = "rejected";
    public const string Completed = "completed";
    public const string PendingManagerPayout = "pending_manager_payout";
    public const string PendingCounterPayout = "pending_counter_payout";

    public static readonly string[] All = { Requested, Pending, Approved, Rejected, Completed, PendingManagerPayout, PendingCounterPayout };
}

public static class RefundPayoutMethodConstants
{
    public const string Cash = "cash";
    public const string BankTransfer = "bank_transfer";
}
