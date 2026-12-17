using System.ComponentModel.DataAnnotations;
using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Contracts.Operations;

public sealed class OperationsRateChangeRequestQueryParameters
{
    public long? FacilityId { get; set; }
    public long? UnitTypeId { get; set; }

    [MaxLength(RateChangeRequestConstants.StatusMaxLength)]
    public string? Status { get; set; }

    [Range(OperationsConstants.DefaultPageNumber, int.MaxValue)]
    public int PageNumber { get; set; } = OperationsConstants.DefaultPageNumber;

    [Range(OperationsConstants.DefaultPageNumber, OperationsConstants.MaxPageSize)]
    public int PageSize { get; set; } = OperationsConstants.DefaultPageSize;
}

public sealed class CreateRateChangeRequestDto : IValidatableObject
{
    [Range(OperationsConstants.MinEntityId, long.MaxValue)]
    public long FacilityId { get; set; }

    [Range(OperationsConstants.MinEntityId, long.MaxValue)]
    public long UnitTypeId { get; set; }

    [Range(OperationsConstants.MinEntityId, long.MaxValue)]
    public long? TargetRateId { get; set; }

    [Range(typeof(decimal), OperationsConstants.MinMoneyText, OperationsConstants.MaxMoneyText, ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)]
    public decimal ProposedMonthlyRate { get; set; }

    /// <summary>Defaults to ProposedMonthlyRate when omitted, in accordance with BR-FIN-01.</summary>
    [Range(typeof(decimal), OperationsConstants.MinMoneyText, OperationsConstants.MaxMoneyText, ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)]
    public decimal? ProposedDepositAmount { get; set; }

    [Range(typeof(decimal), OperationsConstants.MinMoneyText, OperationsConstants.MaxMoneyText, ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)]
    public decimal ProposedBookingFee { get; set; }

    public DateOnly ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }

    [Required]
    public string Reason { get; set; } = string.Empty;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (ValidFrom == default)
            yield return new ValidationResult("ValidFrom is required.", new[] { nameof(ValidFrom) });
        if (ValidTo.HasValue && ValidTo.Value <= ValidFrom)
            yield return new ValidationResult("ValidTo must be later than ValidFrom.", new[] { nameof(ValidTo) });
        if (decimal.Round(ProposedMonthlyRate, OperationsConstants.MoneyDecimalPlaces) != ProposedMonthlyRate)
            yield return new ValidationResult("ProposedMonthlyRate supports at most two decimal places.", new[] { nameof(ProposedMonthlyRate) });
        if (ProposedDepositAmount.HasValue && decimal.Round(ProposedDepositAmount.Value, OperationsConstants.MoneyDecimalPlaces) != ProposedDepositAmount.Value)
            yield return new ValidationResult("ProposedDepositAmount supports at most two decimal places.", new[] { nameof(ProposedDepositAmount) });
        if (decimal.Round(ProposedBookingFee, OperationsConstants.MoneyDecimalPlaces) != ProposedBookingFee)
            yield return new ValidationResult("ProposedBookingFee supports at most two decimal places.", new[] { nameof(ProposedBookingFee) });
    }
}

public sealed class ApproveRateChangeRequestDto
{
    public string? ReviewNote { get; set; }
    public DateOnly? EffectiveValidFrom { get; set; }
    public DateOnly? EffectiveValidTo { get; set; }
}

public sealed class RejectRateChangeRequestDto
{
    [Required]
    public string ReviewNote { get; set; } = string.Empty;
}

public sealed class CancelRateChangeRequestDto
{
    public string? Note { get; set; }
}

public sealed class OperationsRateChangeRequestDto
{
    public long Id { get; set; }
    public long FacilityId { get; set; }
    public string FacilityCode { get; set; } = string.Empty;
    public string FacilityName { get; set; } = string.Empty;
    public long UnitTypeId { get; set; }
    public string UnitTypeCode { get; set; } = string.Empty;
    public string UnitTypeName { get; set; } = string.Empty;
    public long? TargetRateId { get; set; }
    public decimal? CurrentMonthlyRate { get; set; }
    public decimal? CurrentDepositAmount { get; set; }
    public decimal? CurrentBookingFee { get; set; }
    public decimal ProposedMonthlyRate { get; set; }
    public decimal ProposedDepositAmount { get; set; }
    public decimal ProposedBookingFee { get; set; }
    public decimal? MonthlyRateDelta { get; set; }
    public decimal? MonthlyRateDeltaPercent { get; set; }
    public DateOnly ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }
    public DateOnly? EarliestSafeValidFrom { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string Status { get; set; } = RateChangeRequestConstants.Pending;
    public long RequestedBy { get; set; }
    public string RequestedByName { get; set; } = string.Empty;
    public long? ReviewedBy { get; set; }
    public string? ReviewedByName { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public string? ReviewNote { get; set; }
    public long? AppliedRateId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
