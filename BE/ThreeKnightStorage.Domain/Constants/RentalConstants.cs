namespace ThreeKnightStorage.Domain.Constants;

public static class RentalAgreementStatusConstants
{
    public const string Draft = "draft";
    public const string Scheduled = "scheduled";
    public const string Active = "active";
    public const string ExpiringSoon = "expiring_soon";
    public const string Overdue = "overdue";
    public const string Defaulted = "defaulted";
    public const string MoveOutScheduled = "move_out_scheduled";
    public const string CheckoutPending = "checkout_pending";
    public const string Terminated = "terminated";
    public const string Completed = "completed";
    public const string Cancelled = "cancelled";
}

public static class CredentialTypeConstants
{
    public const string Pin = "pin";
    public const string Card = "card";
    public const string Qr = "qr";
    public const string QrCode = "qr";
    public const string Key = "key";
    public const string Mobile = "mobile";
}

public static class CredentialStatusConstants
{
    public const string Active = "active";
    public const string Suspended = "suspended";
    public const string Revoked = "revoked";
    public const string Pending = "pending";
}

public static class HandoverTypeConstants
{
    public const string CheckIn = "check_in";
    public const string CheckOut = "check_out";
    public const string Transfer = "transfer";
}

public static class MoveOutStatusConstants
{
    public const string Requested = "requested";
    public const string Scheduled = "scheduled";
    public const string InProgress = "in_progress";
    public const string InspectionPending = "inspection_pending";
    public const string SettlementPending = "settlement_pending";
    public const string Completed = "completed";
    public const string Cancelled = "cancelled";

    public const string Inspected = "completed";
}

public static class RenewalStatusConstants
{
    public const string PendingPayment = "pending_payment";
    public const string Paid = "paid";
    public const string Approved = "approved";
    public const string Rejected = "rejected";
    public const string Cancelled = "cancelled";

    public const string Requested = "pending_payment";
}

public static class TransferRequestStatusConstants
{
    public const string PendingPayment = "pending_payment";
    public const string Paid = "paid";
    public const string MovedOutInTransit = "moved_out_in_transit";
    public const string CancelledOverdueMoveOut = "cancelled_overdue_move_out";
    public const string Pending = "pending";
    public const string Approved = "approved";
    public const string Scheduled = "scheduled";
    public const string Completed = "completed";
    public const string Rejected = "rejected";
    public const string Cancelled = "cancelled";

    public const string Requested = "pending";
}

public static class TransferTypeConstants
{
    public const string Upgrade = "upgrade";
    public const string Downgrade = "downgrade";
    public const string SameTier = "same_tier";
    public const string Relocation = "relocation";
}

public static class AuthorizedMemberStatusConstants
{
    public const string Active = "active";
    public const string Revoked = "revoked";
}

public static class InspectionStatusConstants
{
    public const string Draft = "draft";
    public const string Assigned = "assigned";
    public const string Pending = "pending";
    public const string Completed = "completed";
    public const string Inspected = "inspected";
    public const string Failed = "failed";

    public const string Passed = "completed";
}

public static class QrTokenPurposeConstants
{
    public const string CheckIn = "checkin";
    public const string MoveOut = "move_out";
}

public static class InspectionTypeConstants
{
    public const string CheckIn = "check_in";
    public const string CheckOut = "check_out";
    public const string Transfer = "transfer";
    public const string Security = "security";
    public const string FireSafety = "fire_safety";
    public const string Routine = "routine";
    public const string Incident = "incident";

    public static readonly string[] All = { CheckIn, CheckOut, Transfer, Security, FireSafety, Routine, Incident };
}

public static class OverallConditionConstants
{
    public const string Good = "good";
    public const string Acceptable = "acceptable";
    public const string Damaged = "damaged";
    public const string Unsafe = "unsafe";

    public static readonly string[] All = { Good, Acceptable, Damaged, Unsafe };
}

public static class InspectionItemConditionConstants
{
    public const string Good = "good";
    public const string Acceptable = "acceptable";
    public const string Damaged = "damaged";
    public const string Missing = "missing";
    public const string NotApplicable = "not_applicable";

    public static readonly string[] All = { Good, Acceptable, Damaged, Missing, NotApplicable };
}

public static class MaintenanceWorkOrderStatusConstants
{
    public const string Open = "open";
    public const string InProgress = "in_progress";
    public const string Completed = "completed";
    public const string Cancelled = "cancelled";
}

public static class ProposalStatusConstants
{
    public const string Pending = "pending";
    public const string Approved = "approved";
    public const string Rejected = "rejected";
}

public static class StaffConstants
{
    public const string AgreementPrefix = "AGR-";
    public const string WorkOrderPrefix = "MWO-";
    public const string DefaultCheckInCondition = OverallConditionConstants.Good;
    public const string DefaultCheckInSummary = "Check-in inspection completed by staff.";
    public const string DefaultMoveOutSummary = "Check-out return inspection performed by staff.";
    public const string DefaultNotApplicable = "N/A";
    public const string DefaultCustomerName = "Customer";
    public const string DefaultCredentialStatusNone = "none";
    public const int DefaultWalkInHoldMinutes = 60;
}

public static class StaffActionConstants
{
    public const string CheckIn = "check_in";
    public const string ConfirmCheckIn = "confirm_checkin";
    public const string TransferMoveOut = "transfer_move_out";
    public const string ConfirmTransferMoveOut = "confirm_transfer_moveout";
    public const string TransferOut = "transfer_out";
    public const string TransferMoveIn = "transfer_move_in";
    public const string ConfirmTransferMoveIn = "confirm_transfer_movein";
    public const string TransferIn = "transfer_in";
    public const string TransferCheckIn = "transfer_check_in";
    public const string MoveOut = "move_out";
    public const string ConfirmMoveOut = "confirm_moveout";
}

public static class MaintenanceCategoryConstants
{
    public const string Cleaning = "cleaning";
    public const string Repair = "repair";
    public const string Routine = "routine";
    public const string Inspection = "inspection";
}

public static class TransferConstants
{
    public const string BillingPeriodPrefix = "TRANSFER:";
    public const string InvoicePrefix = "INV-TRF-";
    public const string DowngradePromoPrefix = "DOWNGRADE-";
}

public static class RentalSuspensionReasons
{
    public const string OverdueDebtExceeded = "Access is currently suspended due to overdue payment exceeding 1 day (BR-REN-03). Please settle your overdue invoices.";
}

public static class PinSyncStatusConstants
{
    public const string Synced = "synced";
    public const string Pending = "pending";
    public const string Failed = "failed";
}

public static class RentalPinMessages
{
    public const string PinSyncPending = "PIN updated successfully. Syncing with door smart lock. Please allow up to 1 minute before using the new PIN at the door.";
    public const string PinSyncCompleted = "PIN updated and synchronized successfully.";
}

public static class RentalLogMessages
{
    public const string RentalsRetrieved = "Customer {CustomerId} retrieved {Count} active/expiring rentals.";
    public const string AccessCredentialsRetrieved = "Customer {CustomerId} retrieved access credentials for agreement {AgreementId}. Status: {Status}";
    public const string PinChanged = "Customer {CustomerId} successfully changed PIN for agreement {AgreementId}.";
    public const string HandoverRecordRetrieved = "Customer {CustomerId} retrieved handover record for agreement {AgreementId}.";
    public const string OutsideBusinessHours = "Access credential request rejected for agreement {AgreementId}. Outside business hours ({Opening}-{Closing}). Current facility time: {CurrentTime}";
    public const string PinLockout = "Agreement {AgreementId} locked out from changing PIN due to too many failed attempts.";
    public const string FailedPinVerification = "Failed current PIN verification for agreement {AgreementId}. Attempt {AttemptCount}/{MaxAttempts}";
    public const string UnlockLockout = "Agreement {AgreementId} locked out from unlocking unit due to too many failed PIN attempts.";
    public const string FailedUnlockVerification = "Failed PIN unlock verification for agreement {AgreementId}. Attempt {AttemptCount}/{MaxAttempts}";
    public const string UnitUnlockedSuccess = "Customer {CustomerId} successfully unlocked storage unit {UnitCode} for agreement {AgreementId}.";
}

public static class RentalUnlockMessages
{
    public const int DefaultRelockAfterSeconds = 30;
    public const string UnitUnlockedFormat = "Kho {0} tại {1} đã được mở khóa thành công. Cửa sẽ tự động khóa lại sau {2} giây.";
}

public static class RentalDefaults
{
    public const string DefaultTimezone = "Asia/Ho_Chi_Minh";
    public const string FallbackWindowsTimezone = "SE Asia Standard Time";
    public const string GateAccessClaimType = "GATE_ACCESS";
    public const string PinLockoutCacheKeyPrefix = "pin_change_failed_attempts:";
    public const string DefaultRefundPreviewNote = "Estimated net refund is subject to staff final on-site inspection and deduction of any pending damages/overdue balances per BR-FIN-02.";
}

public static class RentalPolicyConstants
{
    public const int MaxTransferTransitDays = 7;
    public const int MaxTransferReschedules = 2;
    public const int MaxTransfersPerAgreement = 2;
    [Obsolete("Deprecated flat fallback removed. Use FeeRules via PolicyVersion instead.")]
    public const decimal DefaultCrossFacilityCleaningFee = 0m;
    public const int DefaultMaxFailedPinAttempts = 5;
    public const int DefaultPinLockoutDurationMinutes = 15;
    public const int DefaultQrTtlSeconds = 120;
    public const int DefaultClockSkewLeewaySeconds = 30;
    public const int DefaultEstimatedPinSyncSeconds = 60;
    public const int MinRenewalMonths = 1;
    public const int MaxRenewalMonths = 12;
    public const int DefaultTransferUnpaidHoldMinutes = 15;
    public const int DefaultTransferExpiryCheckIntervalMinutes = 15;
    public const decimal DefaultTransferOverduePenaltyRate = 0.5m;
    public const int DefaultTransferRescheduleCutoffHours = 24;
    public const decimal DefaultDowngradeVoucherDiscountPercent = 10m;
    public const decimal DefaultDowngradeVoucherMaxAmount = 200000m;
    public const int DefaultDowngradeVoucherValidityDays = 90;
    public const int DefaultRenewalHoldMinutes = 15;
    public const int DefaultCheckoutExpirySeconds = 900;
    public const int DefaultCheckInQrTtlDays = 90;
    public const int DefaultMoveOutQrTtlDays = 14;
    public const int DefaultQrTokenTtlDays = 30;
    public const int DefaultTransferInTransitAlertDays = 2;
    public const int DefaultRenewalInvoiceDueDays = 3;
    public const int DefaultDamageInvoiceDueDays = 7;
    public const int DefaultInspectionTaskSlaHours = 24;
    public const int DefaultUpcomingExpiringDays = 14;
    public const int DefaultEscalationLookbackHours = 24;
    public const int DefaultRecurringInvoiceLeadDays = 7;
    public const int DefaultRecurringInvoiceEndDateCutoffDays = 15;
    public const int DefaultExpiringSoonThresholdDays = 7;
    public const int DefaultOverdueToDefaultedDays = 30;
    public const int DefaultLifecycleWorkerIntervalSeconds = 60;
    public const int DefaultMinLifecycleWorkerIntervalSeconds = 15;
    public const int DefaultMinReservationWorkerIntervalSeconds = 10;
    public const int DefaultMaxReservationHoldDurationMinutes = 60;
}

public static class RentalClaimTypes
{
    public const string AgreementId = "agreementId";
    public const string CustomerId = "customerId";
    public const string FacilityId = "facilityId";
    public const string UnitId = "unitId";
    public const string AgreementNo = "agreementNo";
    public const string Type = "type";
}

public static class RentalSecurityConstants
{
    public static readonly HashSet<string> WeakPins = new(StringComparer.Ordinal)
    {
        "012345", "123456", "234567", "345678", "456789", "567890",
        "987654", "876543", "765432", "654321", "543210", "098765"
    };
}
