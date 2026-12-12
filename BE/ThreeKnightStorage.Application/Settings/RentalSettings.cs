using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Application.Settings;

public class RentalSettings
{
    public const string SectionName = "RentalSettings";

    public int MaxFailedPinAttempts { get; set; } = RentalPolicyConstants.DefaultMaxFailedPinAttempts;
    public int PinLockoutDurationMinutes { get; set; } = RentalPolicyConstants.DefaultPinLockoutDurationMinutes;
    public int QrTtlSeconds { get; set; } = RentalPolicyConstants.DefaultQrTtlSeconds;
    public int ClockSkewLeewaySeconds { get; set; } = RentalPolicyConstants.DefaultClockSkewLeewaySeconds;
    public int EstimatedPinSyncSeconds { get; set; } = RentalPolicyConstants.DefaultEstimatedPinSyncSeconds;
    public int MinRenewalMonths { get; set; } = RentalPolicyConstants.MinRenewalMonths;
    public int MaxRenewalMonths { get; set; } = RentalPolicyConstants.MaxRenewalMonths;
    public string DefaultTimezone { get; set; } = RentalDefaults.DefaultTimezone;
    public string DefaultRefundPreviewNote { get; set; } = RentalDefaults.DefaultRefundPreviewNote;

    public int TransferUnpaidHoldMinutes { get; set; } = RentalPolicyConstants.DefaultTransferUnpaidHoldMinutes;
    public int TransferExpiryCheckIntervalMinutes { get; set; } = RentalPolicyConstants.DefaultTransferExpiryCheckIntervalMinutes;
    public decimal TransferOverduePenaltyRate { get; set; } = RentalPolicyConstants.DefaultTransferOverduePenaltyRate;
    public int TransferRescheduleCutoffHours { get; set; } = RentalPolicyConstants.DefaultTransferRescheduleCutoffHours;
    public int MaxTransfersPerAgreement { get; set; } = RentalPolicyConstants.MaxTransfersPerAgreement;
    public int MaxTransferReschedules { get; set; } = RentalPolicyConstants.MaxTransferReschedules;
    public int MaxTransferTransitDays { get; set; } = RentalPolicyConstants.MaxTransferTransitDays;
    [Obsolete("Legacy 50,000 VND flat default is disabled; transfer fees are loaded strictly from core.fee_rules and agreement policy.")]
    public decimal CrossFacilityCleaningFee { get; set; } = 0m;
    public decimal DowngradeVoucherDiscountPercent { get; set; } = RentalPolicyConstants.DefaultDowngradeVoucherDiscountPercent;
    public decimal DowngradeVoucherMaxAmount { get; set; } = RentalPolicyConstants.DefaultDowngradeVoucherMaxAmount;
    public int DowngradeVoucherValidityDays { get; set; } = RentalPolicyConstants.DefaultDowngradeVoucherValidityDays;
    public int RenewalHoldMinutes { get; set; } = RentalPolicyConstants.DefaultRenewalHoldMinutes;
    public int CheckoutExpirySeconds { get; set; } = RentalPolicyConstants.DefaultCheckoutExpirySeconds;
    public int CheckInEscalationCooldownMinutes { get; set; } = TicketConstants.DefaultCheckInEscalationCooldownMinutes;
    public int CheckInEscalationMaxPerDay { get; set; } = TicketConstants.DefaultCheckInEscalationMaxPerDay;
    public int CheckInEscalationLookbackHours { get; set; } = RentalPolicyConstants.DefaultEscalationLookbackHours;
    public int CheckInQrTtlDays { get; set; } = RentalPolicyConstants.DefaultCheckInQrTtlDays;
    public int MoveOutQrTtlDays { get; set; } = RentalPolicyConstants.DefaultMoveOutQrTtlDays;
    public int DefaultQrTokenTtlDays { get; set; } = RentalPolicyConstants.DefaultQrTokenTtlDays;
    public int TransferInTransitAlertDays { get; set; } = RentalPolicyConstants.DefaultTransferInTransitAlertDays;
    public int RenewalInvoiceDueDays { get; set; } = RentalPolicyConstants.DefaultRenewalInvoiceDueDays;
    public int DamageInvoiceDueDays { get; set; } = RentalPolicyConstants.DefaultDamageInvoiceDueDays;
    public int InspectionTaskSlaHours { get; set; } = RentalPolicyConstants.DefaultInspectionTaskSlaHours;
    public int UpcomingExpiringDays { get; set; } = RentalPolicyConstants.DefaultUpcomingExpiringDays;
    public decimal DaysPerBillingMonth { get; set; } = BillingConstants.DaysPerBillingMonth;

    /// <summary>
    /// When true, rejects access credential requests outside facility business hours (07:00 - 21:00).
    /// Default is false to allow 24/7 credential retrieval and smooth testing at night.
    /// </summary>
    public bool EnforceOperatingHours { get; set; } = false;
}
