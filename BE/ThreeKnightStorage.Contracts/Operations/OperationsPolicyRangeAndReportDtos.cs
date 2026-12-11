using System.ComponentModel.DataAnnotations;
using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Contracts.Operations;

public sealed class OperationsPolicyQueryParameters
{
    [MaxLength(OperationsConstants.MaxTextLength)]
    public string? PolicyType { get; set; }

    public DateOnly? EffectiveOn { get; set; }

    [Range(OperationsConstants.DefaultPageNumber, int.MaxValue)]
    public int PageNumber { get; set; } = OperationsConstants.DefaultPageNumber;

    [Range(OperationsConstants.DefaultPageNumber, OperationsConstants.MaxPageSize)]
    public int PageSize { get; set; } = OperationsConstants.DefaultPageSize;
}

public sealed class OperationsCreatePolicyRequest
{
    [Required, MaxLength(OperationsConstants.MaxTextLength)]
    public string PolicyType { get; set; } = string.Empty;

    [Required, MaxLength(64)]
    public string Version { get; set; } = string.Empty;

    [Required]
    public string Content { get; set; } = "{}";

    public DateOnly ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }

    [MaxLength(OperationsConstants.MaxTextLength)]
    public string? Reason { get; set; }

    public bool NotifyCustomers { get; set; } = false;
}

public sealed class OperationsPolicyDto
{
    public long Id { get; set; }
    public string PolicyType { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string Content { get; set; } = "{}";
    public DateOnly ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }
    public long? CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class OperationsPriceRangeQueryParameters
{
    public long? UnitTypeId { get; set; }
    public DateOnly? EffectiveOn { get; set; }

    [Range(OperationsConstants.DefaultPageNumber, int.MaxValue)]
    public int PageNumber { get; set; } = OperationsConstants.DefaultPageNumber;

    [Range(OperationsConstants.DefaultPageNumber, OperationsConstants.MaxPageSize)]
    public int PageSize { get; set; } = OperationsConstants.DefaultPageSize;
}

public sealed class OperationsUpsertPriceRangeRequest
{
    public long? Id { get; set; }

    [Range(OperationsConstants.MinEntityId, long.MaxValue)]
    public long UnitTypeId { get; set; }

    [Range(typeof(decimal), OperationsConstants.MinMoneyText, OperationsConstants.MaxMoneyText, ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)]
    public decimal MinMonthlyRate { get; set; }

    [Range(typeof(decimal), OperationsConstants.MinMoneyText, OperationsConstants.MaxMoneyText, ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)]
    public decimal MaxMonthlyRate { get; set; }

    public DateOnly ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }

    [MaxLength(OperationsConstants.MaxTextLength)]
    public string? Reason { get; set; }
}

public sealed class OperationsPriceRangeDto
{
    public long Id { get; set; }
    public long UnitTypeId { get; set; }
    public string UnitTypeCode { get; set; } = string.Empty;
    public string UnitTypeName { get; set; } = string.Empty;
    public decimal MinMonthlyRate { get; set; }
    public decimal MaxMonthlyRate { get; set; }
    public DateOnly ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }
    public long? CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class OperationsSystemReportQueryParameters
{
    public long? FacilityId { get; set; }
    public long? UnitTypeId { get; set; }

    [MaxLength(64)]
    public string? RentalStatus { get; set; }

    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
}

public sealed class OperationsFacilityPerformanceDto
{
    public long FacilityId { get; set; }
    public string FacilityCode { get; set; } = string.Empty;
    public string FacilityName { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public int TotalUnits { get; set; }
    public int AvailableUnits { get; set; }
    public int OccupiedUnits { get; set; }
    public int MaintenanceUnits { get; set; }
    public decimal OccupancyRatePercent { get; set; }
    public int ActiveAgreements { get; set; }
    public int OverdueAgreements { get; set; }
    public decimal Revenue { get; set; }
}

public sealed class OperationsUnitTypeReportDto
{
    public long UnitTypeId { get; set; }
    public string UnitTypeCode { get; set; } = string.Empty;
    public string UnitTypeName { get; set; } = string.Empty;
    public int TotalUnits { get; set; }
    public int OccupiedUnits { get; set; }
    public decimal OccupancyRatePercent { get; set; }
    public int AgreementCount { get; set; }
    public decimal Revenue { get; set; }
}

public sealed class OperationsRentalStatusReportDto
{
    public string Status { get; set; } = string.Empty;
    public int Count { get; set; }
}

public sealed class OperationsSystemReportDto
{
    public DateTimeOffset GeneratedAt { get; set; }
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
    public decimal TotalRevenue { get; set; }
    public int TotalUnits { get; set; }
    public int AvailableUnits { get; set; }
    public int OccupiedUnits { get; set; }
    public int MaintenanceUnits { get; set; }
    public decimal OverallOccupancyRatePercent { get; set; }
    public int TotalAgreements { get; set; }
    public int OverdueAgreements { get; set; }
    public IReadOnlyList<OperationsFacilityPerformanceDto> FacilityPerformance { get; set; } = Array.Empty<OperationsFacilityPerformanceDto>();
    public IReadOnlyList<OperationsUnitTypeReportDto> UnitTypeBreakdown { get; set; } = Array.Empty<OperationsUnitTypeReportDto>();
    public IReadOnlyList<OperationsRentalStatusReportDto> RentalStatusBreakdown { get; set; } = Array.Empty<OperationsRentalStatusReportDto>();
}

public sealed record OperationsReportExportResult(
    string FileName,
    string ContentType,
    byte[] Content);

public sealed class OperationsUpsertTransferLimitsRequest
{
    public int MaxTransfersPerAgreement { get; set; }
    public int? MaxTransferReschedules { get; set; }
    public int? MaxTransferTransitDays { get; set; }
    public int? TransferRescheduleCutoffHours { get; set; }
    public DateOnly? ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }
    public string Reason { get; set; } = string.Empty;
    public bool NotifyCustomers { get; set; } = false;
}

public sealed record OperationsTransferLimitVersionDto(
    long Id,
    string Version,
    DateOnly ValidFrom,
    DateOnly? ValidTo,
    int MaxTransfersPerAgreement,
    int MaxTransferReschedules,
    int MaxTransferTransitDays,
    int TransferRescheduleCutoffHours,
    string? Reason,
    long? CreatedBy,
    DateTimeOffset CreatedAt
);

public sealed record OperationsTransferLimitAuditEntryDto(
    long AuditLogId,
    string EntityId,
    string Action,
    long? ActorUserId,
    string? ActorEmail,
    string? Reason,
    DateTimeOffset OccurredAt,
    string? OldValues,
    string? NewValues
);

public sealed record OperationsTransferLimitsOverviewDto(
    DateOnly EffectiveOn,
    string Source,
    long? ActivePolicyVersionId,
    string? ActiveVersion,
    DateOnly? ValidFrom,
    DateOnly? ValidTo,
    int MaxTransfersPerAgreement,
    int MaxTransferReschedules,
    int MaxTransferTransitDays,
    int TransferRescheduleCutoffHours,
    string? LastUpdatedReason,
    IReadOnlyList<OperationsTransferLimitVersionDto> Versions,
    IReadOnlyList<OperationsTransferLimitAuditEntryDto> AuditHistory
);
