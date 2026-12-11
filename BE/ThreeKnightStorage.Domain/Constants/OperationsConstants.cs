namespace ThreeKnightStorage.Domain.Constants;

public static class OperationsConstants
{
    public const int DefaultPageNumber = 1;
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
    public const int MaxTextLength = 255;
    public const long MinEntityId = 1;

    public const decimal MinMoney = 0m;
    public const string MinMoneyText = "0";
    public const decimal MinPositiveMoney = 0.01m;
    public const string MinPositiveMoneyText = "0.01";
    public const decimal MaxMoney = 999999999999.99m;
    public const string MaxMoneyText = "999999999999.99";

    public const decimal MinRatePercent = 0.0001m;
    public const string MinRatePercentText = "0.0001";
    public const decimal MaxRatePercent = 999.9999m;
    public const string MaxRatePercentText = "999.9999";
    public const decimal DefaultLateFeeRatePercent = 150m;
    public const string CrossFacilityProcessingFeeCode = "CROSS_FACILITY_PROCESSING_FEE";
    public const string TransferProcessingFeeType = "transfer_processing_fee";
    public const string CleaningFeeType = "cleaning_fee";
    public const string OldUnitCleaningFeeCodePrefix = "OLD_UNIT_CLEANING_UT_";
    public const decimal InitialSeedCrossFacilityProcessingFee = 150_000m;

    public const int MinGraceDays = 0;
    public const int MinUsageLimit = 1;
    public const int MinPerCustomerLimit = 1;
    public const int MoneyDecimalPlaces = 2;
    public const int RatePercentDecimalPlaces = 4;
    public const decimal MaxPercentageDiscount = 100m;
    public const int MaxPromotionRules = 3;
    public const int MaxRuleValueMonths = 12;

    public const string FlatCalculationMethod = "flat";
    public const string PercentageCalculationMethod = "percentage";
    public const string PerDayCalculationMethod = "per_day";
    public const string LateFeeType = "late_fee";
    public const string MinMonthsRuleType = "minimum_months";
    public const string EqualOperator = "eq";
    public const string GreaterThanOrEqualOperator = "gte";
    public const string DefaultConditions = "{}";
    public const string AuditSchema = "core";

    public const string FeeTypeRegex = "^(late_fee|damage_fee|lost_key_fee|maintenance_fee|transfer_processing_fee|cleaning_fee|other)$";
    public const string CalculationMethodRegex = "^(flat|percentage|per_day)$";
    public const string DiscountTypeRegex = "^(percentage|fixed)$";
    public const string PromotionRuleTypeRegex = "^(facility|unit_type|minimum_months)$";
    public const string PromotionOperatorRegex = "^(eq|gte)$";

    // General Rental Policy Types (Business Operations Manager)
    public const string PolicyTypeRentalTerms = "rental_terms";
    public const string PolicyTypeDeposit = "deposit";
    public const string PolicyTypeRenewal = "renewal";
    public const string PolicyTypeCancellation = "cancellation";
    public const string PolicyTypeUnitReturn = "unit_return";
    public const string PolicyTypeOverdue = "overdue";
    public const string PolicyTypeFeeWaiver = "fee_waiver";
    public const string PolicyTypeTransfer = "transfer";

    public static readonly string[] SupportedPolicyTypes =
    [
        PolicyTypeRentalTerms,
        PolicyTypeDeposit,
        PolicyTypeRenewal,
        PolicyTypeCancellation,
        PolicyTypeUnitReturn,
        PolicyTypeOverdue,
        PolicyTypeFeeWaiver,
        PolicyTypeTransfer
    ];

    public const string ReportCsvContentType = "text/csv; charset=utf-8";
    public const string ReportFileNamePrefix = "system-operations-report";
}

public static class PeakAccessAnalyticsConstants
{
    public const int DefaultLookbackDays = 30;
    public const int MaxLookbackDays = 366;
    public const int SlotDurationHours = 4;
    public const int SlotCount = 6;

    public const string ResultFilterGrantedAndDenied = "granted_and_denied";
    public const string ResultFilterAllAlias = "all";
    public const string ResultGranted = "granted";
    public const string ResultDenied = "denied";
    public const string ResultError = "error";
    public const string MultiFacilityTimezoneLabel = "per_facility";
    public const string LegacyMoveOutInspectionType = "move_out";

    public static readonly string[] ValidResultFilters =
    [
        ResultFilterGrantedAndDenied,
        ResultFilterAllAlias,
        ResultGranted,
        ResultDenied,
        ResultError
    ];
}

public static class TransferLimitsPolicyConstants
{
    public const int MinTransfersPerAgreement = 0;
    public const int MaxTransfersPerAgreementUpperBound = 100;
    public const int MinTransferReschedules = 0;
    public const int MaxTransferReschedulesUpperBound = 50;
    public const int MinTransferTransitDays = 0;
    public const int MaxTransferTransitDaysUpperBound = 90;
    public const int MinRescheduleCutoffHours = 0;
    public const int MaxRescheduleCutoffHoursUpperBound = 168;

    public const string JsonKeyMaxTransfers = "max_transfers_per_agreement";
    public const string JsonKeyMaxReschedules = "max_transfer_reschedules";
    public const string JsonKeyMaxTransitDays = "max_transfer_transit_days";
    public const string JsonKeyRescheduleCutoffHours = "transfer_reschedule_cutoff_hours";
    public const string JsonKeyReason = "reason";

    public const string SourcePolicyVersion = "policy_version";
    public const string SourceAppSettingsDefault = "app_settings_default";
    public const string VersionPrefix = "transfer-limits-";
}
