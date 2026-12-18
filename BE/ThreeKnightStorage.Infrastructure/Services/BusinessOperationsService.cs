using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Contracts.Common;
using ThreeKnightStorage.Contracts.Operations;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Persistence;

namespace ThreeKnightStorage.Infrastructure.Services;

public sealed partial class BusinessOperationsService(
    ThreeKnightStorageDbContext db,
    INotificationService? notificationService = null,
    IOptions<NotificationSettings>? notificationOptions = null,
    IOptions<RentalSettings>? rentalOptions = null,
    IOptions<RateChangePolicySettings>? rateChangePolicyOptions = null) : IBusinessOperationsService
{
    private readonly NotificationSettings _notificationSettings = notificationOptions?.Value ?? new NotificationSettings();
    private readonly RentalSettings _rentalSettings = rentalOptions?.Value ?? new RentalSettings();
    private readonly RateChangePolicySettings _rateChangePolicySettings = rateChangePolicyOptions?.Value ?? new RateChangePolicySettings();
    public async Task<PagedResult<OperationsRateDto>> GetRatesAsync(
        OperationsRateQueryParameters query, CancellationToken ct = default)
    {
        var rows = db.FacilityRates.AsNoTracking().Include(r => r.Facility).Include(r => r.UnitType).AsQueryable();
        if (query.FacilityId.HasValue) rows = rows.Where(r => r.FacilityId == query.FacilityId);
        if (query.UnitTypeId.HasValue) rows = rows.Where(r => r.UnitTypeId == query.UnitTypeId);
        if (query.EffectiveOn.HasValue)
            rows = rows.Where(r => r.ValidFrom <= query.EffectiveOn && (r.ValidTo == null || r.ValidTo > query.EffectiveOn));
        return await PageAsync(rows.OrderBy(r => r.FacilityId).ThenBy(r => r.UnitTypeId)
            .ThenByDescending(r => r.ValidFrom).ThenBy(r => r.Id), query.PageNumber, query.PageSize, MapRate, ct);
    }

    public async Task<OperationsRateDto> UpsertRateAsync(
        OperationsUpsertRateRequest request, long actorUserId, CancellationToken ct = default)
    {
        Validate(request);
        await EnsureActorAsync(actorUserId, ct);
        var facility = await GetFacilityAsync(request.FacilityId, ct);
        var unitType = await db.UnitTypes.FirstOrDefaultAsync(t => t.Id == request.UnitTypeId && t.IsActive, ct)
            ?? throw AppException.FromError(OperationsErrors.UnitTypeNotFound);
        var existing = request.Id.HasValue
            ? await db.FacilityRates.FirstOrDefaultAsync(r => r.Id == request.Id, ct)
            : await db.FacilityRates.FirstOrDefaultAsync(r => r.FacilityId == request.FacilityId &&
                r.UnitTypeId == request.UnitTypeId && r.ValidFrom == request.ValidFrom, ct);
        if (request.Id.HasValue && existing is null)
            throw AppException.FromError(OperationsErrors.RateNotFound);

        var deposit = request.DepositAmount ?? request.MonthlyRate;
        var unchanged = existing is not null && existing.FacilityId == request.FacilityId &&
            existing.UnitTypeId == request.UnitTypeId && existing.MonthlyRate == request.MonthlyRate &&
            existing.DepositAmount == deposit && existing.BookingFee == request.BookingFee &&
            existing.ValidFrom == request.ValidFrom && existing.ValidTo == request.ValidTo;
        if (unchanged)
        {
            existing!.Facility = facility;
            existing.UnitType = unitType;
            return MapRate(existing);
        }

        if (existing is not null && await db.Reservations.AnyAsync(r => r.FacilityRateId == existing.Id, ct))
        {
            // Historical snapshots stay immutable, but an operator can close a version
            // and introduce a new one without invalidating any reservation's start date.
            if (existing.FacilityId != request.FacilityId || existing.UnitTypeId != request.UnitTypeId ||
                existing.MonthlyRate != request.MonthlyRate || existing.DepositAmount != deposit ||
                existing.BookingFee != request.BookingFee || existing.ValidFrom != request.ValidFrom)
            {
                var latestResStart = await db.Reservations
                    .Where(r => r.FacilityRateId == existing.Id)
                    .MaxAsync(r => r.StartDate, ct);
                throw AppException.FromError(OperationsErrors.RateInUseUntilDate(latestResStart, latestResStart.AddDays(1)));
            }

            if (request.ValidTo.HasValue)
            {
                var conflictingDates = await db.Reservations
                    .Where(r => r.FacilityRateId == existing.Id && r.StartDate >= request.ValidTo.Value)
                    .Select(r => r.StartDate)
                    .ToListAsync(ct);
                if (conflictingDates.Count > 0)
                {
                    var latestResStart = conflictingDates.Max();
                    throw AppException.FromError(OperationsErrors.RateInUseUntilDate(latestResStart, latestResStart.AddDays(1)));
                }
            }
        }

        // If inserting a newer effective version while an earlier open-ended rate exists,
        // automatically close that open-ended rate at request.ValidFrom (preserving historical reservations).
        FacilityRate? priorOpenRate = null;
        if (existing is null && _rateChangePolicySettings.AutoCloseOpenEndedRateOnApproval)
        {
            priorOpenRate = await db.FacilityRates.FirstOrDefaultAsync(
                r => r.FacilityId == request.FacilityId
                  && r.UnitTypeId == request.UnitTypeId
                  && r.ValidFrom < request.ValidFrom
                  && r.ValidTo == null,
                ct);

            if (priorOpenRate is not null)
            {
                var conflictingDates = await db.Reservations
                    .Where(r => r.FacilityRateId == priorOpenRate.Id && r.StartDate >= request.ValidFrom)
                    .Select(r => r.StartDate)
                    .ToListAsync(ct);
                if (conflictingDates.Count > 0)
                {
                    var latestResStart = conflictingDates.Max();
                    throw AppException.FromError(OperationsErrors.RateInUseUntilDate(latestResStart, latestResStart.AddDays(1)));
                }
            }
        }

        var id = existing?.Id ?? 0;
        var closedPriorId = priorOpenRate?.Id ?? 0;
        // Effective periods use [ValidFrom, ValidTo), matching the SQL triggers.
        if (await db.FacilityRates.AnyAsync(r => r.Id != id && r.Id != closedPriorId
            && r.FacilityId == request.FacilityId && r.UnitTypeId == request.UnitTypeId
            && (r.ValidTo == null || request.ValidFrom < r.ValidTo)
            && (request.ValidTo == null || r.ValidFrom < request.ValidTo), ct))
            throw AppException.FromError(OperationsErrors.RateOverlap);

        var isNewOrPricingChanged = existing is null
            || existing.MonthlyRate != request.MonthlyRate
            || existing.DepositAmount != deposit
            || existing.BookingFee != request.BookingFee
            || existing.ValidFrom != request.ValidFrom;

        var old = existing is null ? null : JsonSerializer.Serialize(MapRate(existing));
        var rate = existing ?? new FacilityRate { CreatedAt = DateTimeOffset.UtcNow, CreatedBy = actorUserId };
        rate.FacilityId = facility.Id;
        rate.Facility = facility;
        rate.UnitTypeId = unitType.Id;
        rate.UnitType = unitType;
        rate.MonthlyRate = request.MonthlyRate;
        rate.DepositAmount = deposit;
        rate.BookingFee = request.BookingFee;
        rate.ValidFrom = request.ValidFrom;
        rate.ValidTo = request.ValidTo;

        IDbContextTransaction? autoCloseTx = null;
        if (priorOpenRate is not null && db.Database.IsSqlServer() && db.Database.CurrentTransaction is null)
        {
            autoCloseTx = await db.Database.BeginTransactionAsync(ct);
        }

        try
        {
            if (priorOpenRate is not null)
            {
                // Persist closed ValidTo first so SQL Server trg_facility_rate_no_overlap sees non-overlapping ranges.
                priorOpenRate.ValidTo = request.ValidFrom;
                await db.SaveChangesAsync(ct);
            }

            if (existing is null) db.FacilityRates.Add(rate);
            await SaveWithAuditAsync(actorUserId, nameof(FacilityRate), existing?.Id.ToString() ??
                $"{rate.FacilityId}:{rate.UnitTypeId}:{rate.ValidFrom:yyyy-MM-dd}", old, MapRate(rate), ct);

            if (autoCloseTx is not null)
                await autoCloseTx.CommitAsync(ct);
        }
        catch
        {
            if (autoCloseTx is not null)
                await autoCloseTx.RollbackAsync(ct);
            throw;
        }
        finally
        {
            if (autoCloseTx is not null)
                await autoCloseTx.DisposeAsync();
        }

        if (isNewOrPricingChanged)
            await NotifyRateChangedAsync(rate, ct);

        return MapRate(rate);
    }

    public async Task<IReadOnlyList<OperationsRateDto>> BulkUpsertRatesAsync(
        BulkUpsertRatesRequest request, long actorUserId, CancellationToken ct = default)
    {
        if (request == null || request.Rates == null || request.Rates.Count == 0)
            throw AppException.FromError(OperationsErrors.InvalidRequest);

        await EnsureActorAsync(actorUserId, ct);
        var facility = await GetFacilityAsync(request.FacilityId, ct);

        // Pre-validate all unit types exist in 1 batch query
        var unitTypeIds = request.Rates.Select(r => r.UnitTypeId).Distinct().ToList();
        var existingUnitTypeIds = await db.UnitTypes
            .Where(t => unitTypeIds.Contains(t.Id) && t.IsActive)
            .Select(t => t.Id)
            .ToListAsync(ct);

        if (existingUnitTypeIds.Count != unitTypeIds.Count)
            throw AppException.FromError(OperationsErrors.UnitTypeNotFound);

        // Atomic transaction boundary for the entire bulk batch
        IDbContextTransaction? transaction = null;
        if (db.Database.IsSqlServer())
        {
            transaction = await db.Database.BeginTransactionAsync(ct);
        }

        try
        {
            var results = new List<OperationsRateDto>();
            foreach (var rateItem in request.Rates)
            {
                var singleRequest = new OperationsUpsertRateRequest
                {
                    FacilityId = request.FacilityId,
                    UnitTypeId = rateItem.UnitTypeId,
                    MonthlyRate = rateItem.MonthlyRate,
                    DepositAmount = rateItem.DepositAmount,
                    BookingFee = rateItem.BookingFee,
                    ValidFrom = request.ValidFrom,
                    ValidTo = request.ValidTo
                };
                var result = await UpsertRateAsync(singleRequest, actorUserId, ct);
                results.Add(result);
            }

            if (transaction != null)
            {
                await transaction.CommitAsync(ct);
            }

            return results;
        }
        catch
        {
            if (transaction != null)
            {
                await transaction.RollbackAsync(ct);
            }
            throw;
        }
        finally
        {
            if (transaction != null)
            {
                await transaction.DisposeAsync();
            }
        }
    }

    public async Task<PagedResult<OperationsFeeDto>> GetFeesAsync(
        OperationsFeeQueryParameters query, CancellationToken ct = default)
    {
        var rows = db.FeeRules.AsNoTracking().Include(r => r.Facility).AsQueryable();
        if (query.GlobalOnly) rows = rows.Where(r => r.FacilityId == null);
        else if (query.FacilityId.HasValue) rows = rows.Where(r => r.FacilityId == query.FacilityId || r.FacilityId == null);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim().ToUpperInvariant();
            rows = rows.Where(r => r.Code.ToUpper().Contains(search));
        }
        if (!string.IsNullOrWhiteSpace(query.FeeType))
        {
            var type = query.FeeType.Trim().ToLowerInvariant();
            rows = rows.Where(r => r.FeeType == type);
        }
        if (query.IsActive.HasValue) rows = rows.Where(r => r.IsActive == query.IsActive);
        if (query.EffectiveOn.HasValue)
            rows = rows.Where(r => r.ValidFrom <= query.EffectiveOn && (r.ValidTo == null || r.ValidTo > query.EffectiveOn));
        return await PageAsync(rows.OrderBy(r => r.Code).ThenBy(r => r.FacilityId)
            .ThenByDescending(r => r.ValidFrom).ThenBy(r => r.Id), query.PageNumber, query.PageSize, MapFee, ct);
    }

    public async Task<OperationsFeeDto> UpsertFeeAsync(
        OperationsUpsertFeeRequest request, long actorUserId, CancellationToken ct = default)
    {
        Validate(request);
        await EnsureActorAsync(actorUserId, ct);
        var facility = request.FacilityId.HasValue ? await GetFacilityAsync(request.FacilityId.Value, ct) : null;
        var code = request.Code.Trim().ToUpperInvariant();
        var type = request.FeeType.Trim().ToLowerInvariant();
        var method = request.CalculationMethod.Trim().ToLowerInvariant();
        var conditions = ValidateFeeConditions(request, type, method);

        var isTransferFee = type == OperationsConstants.TransferProcessingFeeType;
        var isCleaningFee = type == OperationsConstants.CleaningFeeType;
        long? cleaningUnitTypeId = null;

        if (isTransferFee || isCleaningFee)
        {
            if (string.IsNullOrWhiteSpace(request.Reason))
                throw AppException.FromError(OperationsErrors.FeeChangeReasonRequired);

            if (method != OperationsConstants.FlatCalculationMethod || !request.Amount.HasValue)
                throw AppException.FromError(OperationsErrors.InvalidFeeRule);
        }

        if (isTransferFee)
        {
            if (request.FacilityId.HasValue)
                throw AppException.FromError(OperationsErrors.InvalidFeeRule);

            code = OperationsConstants.CrossFacilityProcessingFeeCode;
            if (request.Amount!.Value < OperationsConstants.MinMoney || request.Amount.Value > OperationsConstants.MaxMoney)
                throw AppException.FromError(OperationsErrors.InvalidMoney);

            conditions = SerializeTransferFeeConditions(conditions, null, request.Reason!.Trim(), "cross_facility");
        }
        else if (isCleaningFee)
        {
            cleaningUnitTypeId = ResolveUnitTypeId(request.UnitTypeId, conditions);
            if (!cleaningUnitTypeId.HasValue || cleaningUnitTypeId.Value <= 0)
                throw AppException.FromError(OperationsErrors.CleaningFeeUnitTypeRequired);

            if (!await db.UnitTypes.AnyAsync(t => t.Id == cleaningUnitTypeId.Value && t.IsActive, ct))
                throw AppException.FromError(OperationsErrors.UnitTypeNotFound);

            code = $"{OperationsConstants.OldUnitCleaningFeeCodePrefix}{cleaningUnitTypeId.Value}";
            conditions = SerializeTransferFeeConditions(conditions, cleaningUnitTypeId.Value, request.Reason!.Trim(), "old_unit_cleaning");
        }
        else if (!string.IsNullOrWhiteSpace(request.Reason))
        {
            conditions = SerializeTransferFeeConditions(conditions, request.UnitTypeId, request.Reason.Trim(), null);
        }

        var existing = request.Id.HasValue
            ? await db.FeeRules.FirstOrDefaultAsync(f => f.Id == request.Id, ct)
            : await db.FeeRules.FirstOrDefaultAsync(f => f.FacilityId == request.FacilityId &&
                f.Code.ToUpper() == code && f.ValidFrom == request.ValidFrom, ct);
        if (request.Id.HasValue && existing is null)
            throw AppException.FromError(OperationsErrors.FeeNotFound);

        if (existing is not null && (isTransferFee || isCleaningFee ||
            existing.FeeType == OperationsConstants.TransferProcessingFeeType ||
            existing.FeeType == OperationsConstants.CleaningFeeType))
        {
            var isReferenced = await db.UnitTransferRequests.AnyAsync(
                t => t.ProcessingFeeRuleId == existing.Id || t.CleaningFeeRuleId == existing.Id, ct);
            var alreadyEffective = existing.ValidFrom < BusinessDateToday();

            if (isReferenced || alreadyEffective)
            {
                var coreChanged = existing.FacilityId != request.FacilityId
                    || !string.Equals(existing.Code, code, StringComparison.OrdinalIgnoreCase)
                    || existing.FeeType != type
                    || existing.CalculationMethod != method
                    || existing.Amount != request.Amount
                    || existing.RatePercent != request.RatePercent
                    || existing.ValidFrom != request.ValidFrom
                    || existing.IsActive != request.IsActive;
                if (coreChanged)
                    throw AppException.FromError(OperationsErrors.FeeRuleInUse);

                if (request.ValidTo.HasValue && await db.UnitTransferRequests.AnyAsync(
                    t => (t.ProcessingFeeRuleId == existing.Id || t.CleaningFeeRuleId == existing.Id)
                         && t.MoveOutDate >= request.ValidTo.Value, ct))
                    throw AppException.FromError(OperationsErrors.FeeRuleInUse);
            }
        }

        var id = existing?.Id ?? 0;
        if (await db.FeeRules.AnyAsync(f => f.Id != id && f.FacilityId == request.FacilityId &&
            f.Code.ToUpper() == code && (f.ValidTo == null || request.ValidFrom < f.ValidTo) &&
            (request.ValidTo == null || f.ValidFrom < request.ValidTo), ct))
            throw AppException.FromError(OperationsErrors.FeeOverlap);
        var isNewOrPricingChanged = existing is null
            || existing.Amount != request.Amount
            || existing.RatePercent != request.RatePercent
            || existing.ValidFrom != request.ValidFrom
            || existing.IsActive != request.IsActive;

        var old = existing is null ? null : JsonSerializer.Serialize(MapFee(existing));
        var fee = existing ?? new FeeRule { CreatedAt = DateTimeOffset.UtcNow, CreatedBy = actorUserId };
        fee.FacilityId = request.FacilityId;
        fee.Facility = facility;
        fee.Code = code;
        fee.FeeType = type;
        fee.CalculationMethod = method;
        fee.Amount = request.Amount;
        fee.RatePercent = request.RatePercent;
        fee.GraceDays = request.GraceDays;
        fee.Conditions = conditions;
        fee.ValidFrom = request.ValidFrom;
        fee.ValidTo = request.ValidTo;
        fee.IsActive = request.IsActive;
        if (existing is null) db.FeeRules.Add(fee);
        await SaveWithAuditAsync(actorUserId, nameof(FeeRule), existing?.Id.ToString() ??
            $"{request.FacilityId}:{code}:{request.ValidFrom:yyyy-MM-dd}", old, MapFee(fee), ct);

        if (isNewOrPricingChanged && fee.IsActive)
            await NotifyFeeRuleChangedAsync(fee, request.Reason, ct);

        return await EnrichFeeDtoAsync(fee, ct);
    }

    public async Task<AdminTransferFeeOverviewDto> GetTransferFeeOverviewAsync(
        DateOnly? effectiveOn = null, CancellationToken ct = default)
    {
        var rulesQuery = db.FeeRules
            .AsNoTracking()
            .Include(r => r.Facility)
            .Where(r => r.FeeType == OperationsConstants.TransferProcessingFeeType
                     || r.FeeType == OperationsConstants.CleaningFeeType);

        if (effectiveOn.HasValue)
        {
            var date = effectiveOn.Value;
            rulesQuery = rulesQuery.Where(r => r.IsActive && r.ValidFrom <= date && (r.ValidTo == null || r.ValidTo > date));
        }

        var rules = await rulesQuery
            .OrderBy(r => r.FeeType)
            .ThenBy(r => r.Code)
            .ThenByDescending(r => r.ValidFrom)
            .ToListAsync(ct);

        var unitTypeNames = await db.UnitTypes.AsNoTracking()
            .ToDictionaryAsync(u => u.Id, u => u.Name, ct);

        var processingFees = new List<OperationsFeeDto>();
        var cleaningFees = new List<OperationsFeeDto>();

        foreach (var rule in rules)
        {
            var dto = MapFee(rule);
            if (dto.UnitTypeId.HasValue && unitTypeNames.TryGetValue(dto.UnitTypeId.Value, out var unitTypeName))
                dto.UnitTypeName = unitTypeName;

            if (rule.FeeType == OperationsConstants.TransferProcessingFeeType)
                processingFees.Add(dto);
            else
                cleaningFees.Add(dto);
        }

        var auditRows = await db.AuditLogs
            .AsNoTracking()
            .Include(a => a.ActorUser)
            .Where(a => a.EntityType == nameof(FeeRule))
            .OrderByDescending(a => a.OccurredAt)
            .ThenByDescending(a => a.Id)
            .Take(50)
            .ToListAsync(ct);

        var auditHistory = auditRows.Select(a => new AdminFeeAuditEntryDto
        {
            AuditLogId = a.Id,
            EntityId = a.EntityId,
            Action = a.Action,
            ActorUserId = a.ActorUserId,
            ActorEmail = a.ActorUser?.Email,
            Reason = ExtractJsonStringProperty(a.NewValues, "Reason") ?? ExtractJsonStringProperty(a.NewValues, "reason"),
            OccurredAt = a.OccurredAt,
            OldValues = a.OldValues,
            NewValues = a.NewValues
        }).ToList();

        return new AdminTransferFeeOverviewDto
        {
            ProcessingFees = processingFees,
            CleaningFees = cleaningFees,
            AuditHistory = auditHistory
        };
    }

    public Task<OperationsFeeDto> UpsertTransferProcessingFeeAsync(
        AdminUpsertTransferProcessingFeeRequest request, long actorUserId, CancellationToken ct = default)
    {
        var upsert = new OperationsUpsertFeeRequest
        {
            Id = request.Id,
            FacilityId = null,
            Code = OperationsConstants.CrossFacilityProcessingFeeCode,
            FeeType = OperationsConstants.TransferProcessingFeeType,
            CalculationMethod = OperationsConstants.FlatCalculationMethod,
            Amount = request.Amount,
            GraceDays = 0,
            Conditions = "{}",
            ValidFrom = request.ValidFrom,
            ValidTo = request.ValidTo,
            IsActive = request.IsActive,
            Reason = request.Reason
        };
        return UpsertFeeAsync(upsert, actorUserId, ct);
    }

    public Task<OperationsFeeDto> UpsertOldUnitCleaningFeeAsync(
        AdminUpsertOldUnitCleaningFeeRequest request, long actorUserId, CancellationToken ct = default)
    {
        var upsert = new OperationsUpsertFeeRequest
        {
            Id = request.Id,
            FacilityId = request.FacilityId,
            UnitTypeId = request.UnitTypeId,
            Code = $"{OperationsConstants.OldUnitCleaningFeeCodePrefix}{request.UnitTypeId}",
            FeeType = OperationsConstants.CleaningFeeType,
            CalculationMethod = OperationsConstants.FlatCalculationMethod,
            Amount = request.Amount,
            GraceDays = 0,
            Conditions = "{}",
            ValidFrom = request.ValidFrom,
            ValidTo = request.ValidTo,
            IsActive = request.IsActive,
            Reason = request.Reason
        };
        return UpsertFeeAsync(upsert, actorUserId, ct);
    }

    public async Task<PagedResult<OperationsPromotionDto>> GetPromotionsAsync(
        OperationsPromotionQueryParameters query, CancellationToken ct = default)
    {
        var rows = db.Promotions.AsNoTracking().Include(p => p.PromotionRules).AsQueryable();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim().ToUpperInvariant();
            rows = rows.Where(p => p.Code.ToUpper().Contains(search) || p.Name.ToUpper().Contains(search));
        }
        if (!string.IsNullOrWhiteSpace(query.DiscountType))
        {
            var type = query.DiscountType.Trim().ToLowerInvariant();
            rows = rows.Where(p => p.DiscountType == type);
        }
        if (query.IsActive.HasValue) rows = rows.Where(p => p.IsActive == query.IsActive);
        if (query.EffectiveAt.HasValue)
            rows = rows.Where(p => p.ValidFrom <= query.EffectiveAt && p.ValidTo >= query.EffectiveAt);
        return await PageAsync(rows.OrderByDescending(p => p.CreatedAt).ThenBy(p => p.Id),
            query.PageNumber, query.PageSize, MapPromotion, ct);
    }

    public async Task<OperationsPromotionDto> CreatePromotionAsync(
        OperationsCreatePromotionRequest request, long actorUserId, CancellationToken ct = default)
    {
        Validate(request);
        await EnsureActorAsync(actorUserId, ct);
        var code = request.Code.Trim().ToUpperInvariant();
        if (await db.Promotions.AnyAsync(p => p.Code.ToUpper() == code, ct))
            throw AppException.FromError(OperationsErrors.DuplicatePromotionCode);
        var rules = new List<PromotionRule>();
        var types = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in request.Rules)
        {
            if (rule is null) throw AppException.FromError(OperationsErrors.InvalidPromotionRule);
            Validate(rule);
            var type = rule.RuleType.Trim().ToLowerInvariant();
            var op = rule.Operator.Trim().ToLowerInvariant();
            if (!types.Add(type) || !long.TryParse(rule.RuleValue, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value <= 0)
                throw AppException.FromError(OperationsErrors.InvalidPromotionRule);
            if (type == PromotionRuleTypeConstants.Facility && op == OperationsConstants.EqualOperator)
                await GetFacilityAsync(value, ct);
            else if (type == PromotionRuleTypeConstants.UnitType && op == OperationsConstants.EqualOperator)
            {
                if (!await db.UnitTypes.AnyAsync(t => t.Id == value && t.IsActive, ct))
                    throw AppException.FromError(OperationsErrors.UnitTypeNotFound);
            }
            else if (type != OperationsConstants.MinMonthsRuleType ||
                op != OperationsConstants.GreaterThanOrEqualOperator || value > 12)
                throw AppException.FromError(OperationsErrors.InvalidPromotionRule);
            rules.Add(new PromotionRule { RuleType = type, Operator = op, RuleValue = value.ToString(CultureInfo.InvariantCulture) });
        }
        var promotion = new Promotion
        {
            Code = code, Name = request.Name.Trim(), Description = request.Description?.Trim(),
            DiscountType = request.DiscountType.Trim().ToLowerInvariant(), DiscountValue = request.DiscountValue,
            MaxDiscountAmount = request.MaxDiscountAmount, UsageLimit = request.UsageLimit,
            PerCustomerLimit = request.PerCustomerLimit, ValidFrom = request.ValidFrom, ValidTo = request.ValidTo,
            IsActive = request.IsActive, CreatedBy = actorUserId, CreatedAt = DateTimeOffset.UtcNow,
            PromotionRules = rules
        };
        db.Promotions.Add(promotion);
        await SaveWithAuditAsync(actorUserId, nameof(Promotion), code, null, MapPromotion(promotion), ct);
        if (promotion.IsActive)
        {
            await NotifyPromotionLaunchedAsync(promotion, ct);
        }
        return MapPromotion(promotion);
    }

    public async Task<OperationsPromotionDto> UpdatePromotionStatusAsync(long id,
        OperationsUpdatePromotionStatusRequest request, long actorUserId, CancellationToken ct = default)
    {
        Validate(request);
        await EnsureActorAsync(actorUserId, ct);
        var promotion = await db.Promotions.Include(p => p.PromotionRules).FirstOrDefaultAsync(p => p.Id == id, ct)
            ?? throw AppException.FromError(OperationsErrors.PromotionNotFound);
        var wasActive = promotion.IsActive;
        var old = JsonSerializer.Serialize(MapPromotion(promotion));
        promotion.IsActive = request.IsActive!.Value;
        await SaveWithAuditAsync(actorUserId, nameof(Promotion), id.ToString(), old, MapPromotion(promotion), ct);
        if (!wasActive && promotion.IsActive)
        {
            await NotifyPromotionLaunchedAsync(promotion, ct);
        }
        return MapPromotion(promotion);
    }

    public async Task<OperationsFacilityDto> CreateFacilityAsync(
        OperationsCreateFacilityRequest request, long actorUserId, CancellationToken ct = default)
    {
        Validate(request);
        await EnsureActorAsync(actorUserId, ct);
        ValidateTimezone(request.Timezone);
        var code = request.Code.Trim().ToUpperInvariant();
        if (await db.Facilities.AnyAsync(f => f.Code.ToUpper() == code, ct))
            throw AppException.FromError(OperationsErrors.DuplicateFacilityCode);
        var facility = new Facility { CreatedAt = DateTimeOffset.UtcNow };
        ApplyFacility(facility, request);
        db.Facilities.Add(facility);
        await SaveWithAuditAsync(actorUserId, nameof(Facility), code, null, MapFacility(facility), ct);
        return MapFacility(facility);
    }

    public async Task<OperationsFacilityDto> UpdateFacilityAsync(
        OperationsUpdateFacilityRequest request, long actorUserId, CancellationToken ct = default)
    {
        Validate(request);
        await EnsureActorAsync(actorUserId, ct);
        ValidateTimezone(request.Timezone);
        var facility = await GetFacilityAsync(request.Id, ct);
        var code = request.Code.Trim().ToUpperInvariant();
        if (await db.Facilities.AnyAsync(f => f.Id != request.Id && f.Code.ToUpper() == code, ct))
            throw AppException.FromError(OperationsErrors.DuplicateFacilityCode);
        var old = JsonSerializer.Serialize(MapFacility(facility));
        ApplyFacility(facility, request);
        await SaveWithAuditAsync(actorUserId, nameof(Facility), facility.Id.ToString(), old, MapFacility(facility), ct);
        return MapFacility(facility);
    }

    public async Task<PagedResult<OperationsFacilityDto>> GetFacilitiesAsync(
        OperationsFacilityQueryParameters query, CancellationToken ct = default)
    {
        var rows = db.Facilities.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim().ToLower();
            rows = rows.Where(f => f.Code.ToLower().Contains(search) || f.Name.ToLower().Contains(search) || f.City.ToLower().Contains(search));
        }
        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            var status = query.Status.Trim().ToLower();
            rows = rows.Where(f => f.Status.ToLower() == status);
        }
        if (!string.IsNullOrWhiteSpace(query.City))
        {
            var city = query.City.Trim().ToLower();
            rows = rows.Where(f => f.City.ToLower().Contains(city));
        }

        return await PageAsync(rows.OrderBy(f => f.City).ThenBy(f => f.Name).ThenBy(f => f.Id),
            query.PageNumber, query.PageSize, MapFacility, ct);
    }

    private static void ApplyFacility(Facility facility, OperationsCreateFacilityRequest request)
    {
        facility.Code = request.Code.Trim().ToUpperInvariant();
        facility.Name = request.Name.Trim();
        facility.AddressLine = request.AddressLine.Trim();
        facility.City = request.City.Trim();
        facility.Ward = request.Ward?.Trim();
        facility.District = request.District?.Trim();
        facility.Latitude = request.Latitude;
        facility.Longitude = request.Longitude;
        facility.Timezone = request.Timezone.Trim();
        facility.OpeningTime = request.OpeningTime;
        facility.ClosingTime = request.ClosingTime;
        facility.Status = request.Status.Trim().ToLowerInvariant();
        facility.UpdatedAt = DateTimeOffset.UtcNow;
    }

    private async Task EnsureActorAsync(long actorUserId, CancellationToken ct)
    {
        if (!await db.Users.AnyAsync(u => u.Id == actorUserId && u.Status == UserStatusConstants.Active, ct))
            throw AppException.FromError(ThreeKnightStorage.Domain.Common.Error.Forbidden(
                "Operations.ActorInactive", "The acting user must be an active account."));
    }

    private async Task<Facility> GetFacilityAsync(long id, CancellationToken ct) =>
        await db.Facilities.FirstOrDefaultAsync(f => f.Id == id, ct)
            ?? throw AppException.FromError(OperationsErrors.FacilityNotFound);

    private static void Validate(object request)
    {
        var results = new List<ValidationResult>();
        if (!Validator.TryValidateObject(request, new ValidationContext(request), results, true))
            throw AppException.FromError(ThreeKnightStorage.Domain.Common.Error.Validation(
                OperationsErrors.InvalidRequest.Code, string.Join(" ", results.Select(r => r.ErrorMessage))));
    }

    private static void ValidateTimezone(string timezone)
    {
        try { TimeZoneInfo.FindSystemTimeZoneById(timezone.Trim()); }
        catch (TimeZoneNotFoundException) { throw AppException.FromError(OperationsErrors.InvalidTimezone); }
        catch (InvalidTimeZoneException) { throw AppException.FromError(OperationsErrors.InvalidTimezone); }
    }

    private static string ValidateFeeConditions(OperationsUpsertFeeRequest request, string type, string method)
    {
        try
        {
            using var doc = JsonDocument.Parse(request.Conditions);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) throw AppException.FromError(OperationsErrors.InvalidRequest);
            if (type == OperationsConstants.LateFeeType)
            {
                if (doc.RootElement.TryGetProperty("start_day", out var day) &&
                    (day.ValueKind != JsonValueKind.Number || !day.TryGetInt32(out var start) || start < 1))
                {
                    throw AppException.FromError(OperationsErrors.InvalidRequest);
                }

                if (method == OperationsConstants.PercentageCalculationMethod)
                {
                    if (!request.RatePercent.HasValue || request.RatePercent.Value <= 0m)
                        throw AppException.FromError(OperationsErrors.InvalidLateFee);

                    if (doc.RootElement.TryGetProperty("base", out var basis))
                    {
                        var basisValue = basis.ValueKind == JsonValueKind.String ? basis.GetString()?.Trim().ToLowerInvariant() : null;
                        if (basisValue is not ("daily_rent" or "monthly_rent"))
                            throw AppException.FromError(OperationsErrors.InvalidRequest);
                    }
                }
                else if (method is OperationsConstants.FlatCalculationMethod or OperationsConstants.PerDayCalculationMethod)
                {
                    if (!request.Amount.HasValue || request.Amount.Value < OperationsConstants.MinMoney)
                        throw AppException.FromError(OperationsErrors.InvalidLateFee);
                }
                else
                {
                    throw AppException.FromError(OperationsErrors.InvalidLateFee);
                }
            }
            return doc.RootElement.GetRawText();
        }
        catch (JsonException) { throw AppException.FromError(OperationsErrors.InvalidRequest); }
    }

    private async Task SaveWithAuditAsync(long actorUserId, string entityType, string entityId,
        string? oldValues, object newValues, CancellationToken ct)
    {
        if (entityId.Length > 255) entityId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(entityId)));
        // A single SaveChanges makes the configuration change and its audit record atomic.
        db.AuditLogs.Add(new AuditLog
        {
            ActorUserId = actorUserId, EntitySchema = AdminConstants.DefaultAuditSchema,
            EntityType = entityType, EntityId = entityId,
            Action = oldValues is null ? AuditActionConstants.Create : AuditActionConstants.Update,
            OldValues = oldValues, NewValues = JsonSerializer.Serialize(newValues), OccurredAt = DateTimeOffset.UtcNow
        });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException sql &&
            sql.Number is 2601 or 2627 or 51003 or 51005)
        {
            throw AppException.FromError(OperationsErrors.Conflict, ex);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException sql && sql.Number is 547 or 51022)
        {
            throw AppException.FromError(OperationsErrors.InvalidRequest, ex);
        }
    }

    private static async Task<PagedResult<TDto>> PageAsync<TEntity, TDto>(IQueryable<TEntity> rows,
        int pageNumber, int pageSize, Func<TEntity, TDto> map, CancellationToken ct) where TEntity : class
    {
        pageSize = pageSize < 1 ? OperationsConstants.DefaultPageSize : Math.Min(pageSize, OperationsConstants.MaxPageSize);
        pageNumber = Math.Clamp(pageNumber, 1, int.MaxValue / pageSize);
        var total = await rows.CountAsync(ct);
        var items = await rows.Skip((pageNumber - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new PagedResult<TDto>(items.Select(map).ToList(), total, pageNumber, pageSize);
    }

    private static OperationsRateDto MapRate(FacilityRate rate) => new()
    {
        Id = rate.Id, FacilityId = rate.FacilityId, FacilityName = rate.Facility?.Name ?? string.Empty,
        UnitTypeId = rate.UnitTypeId, UnitTypeName = rate.UnitType?.Name ?? string.Empty,
        MonthlyRate = rate.MonthlyRate, DepositAmount = rate.DepositAmount, BookingFee = rate.BookingFee,
        ValidFrom = rate.ValidFrom, ValidTo = rate.ValidTo, CreatedBy = rate.CreatedBy, CreatedAt = rate.CreatedAt
    };

    private async Task<OperationsFeeDto> EnrichFeeDtoAsync(FeeRule fee, CancellationToken ct)
    {
        var dto = MapFee(fee);
        if (dto.UnitTypeId.HasValue)
        {
            dto.UnitTypeName = await db.UnitTypes.AsNoTracking()
                .Where(u => u.Id == dto.UnitTypeId.Value)
                .Select(u => u.Name)
                .FirstOrDefaultAsync(ct);
        }
        return dto;
    }

    private static DateOnly BusinessDateToday()
    {
        try
        {
            var tz = TimeZoneInfo.FindSystemTimeZoneById(TimezoneConstants.DefaultVietnam);
            return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, tz).DateTime);
        }
        catch (TimeZoneNotFoundException)
        {
            return DateOnly.FromDateTime(DateTimeOffset.UtcNow.UtcDateTime);
        }
    }

    private static long? ResolveUnitTypeId(long? explicitUnitTypeId, string conditionsJson)
    {
        if (explicitUnitTypeId.HasValue && explicitUnitTypeId.Value > 0)
            return explicitUnitTypeId.Value;

        if (string.IsNullOrWhiteSpace(conditionsJson)) return null;
        try
        {
            using var doc = JsonDocument.Parse(conditionsJson);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("unit_type_id", out var el) &&
                el.ValueKind == JsonValueKind.Number &&
                el.TryGetInt64(out var id))
            {
                return id;
            }
        }
        catch (JsonException) { }
        return null;
    }

    private static string SerializeTransferFeeConditions(string baseConditionsJson, long? unitTypeId, string? reason, string? scope)
    {
        var dict = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(baseConditionsJson))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<Dictionary<string, object?>>(baseConditionsJson);
                if (parsed != null)
                {
                    foreach (var kv in parsed) dict[kv.Key] = kv.Value;
                }
            }
            catch (JsonException) { }
        }
        if (!string.IsNullOrWhiteSpace(scope)) dict["scope"] = scope;
        if (unitTypeId.HasValue && unitTypeId.Value > 0) dict["unit_type_id"] = unitTypeId.Value;
        if (!string.IsNullOrWhiteSpace(reason)) dict["reason"] = reason;
        return JsonSerializer.Serialize(dict);
    }

    private static string? ExtractJsonStringProperty(string? json, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty(propertyName, out var el) &&
                el.ValueKind == JsonValueKind.String)
            {
                return el.GetString();
            }
        }
        catch (JsonException) { }
        return null;
    }

    private static OperationsFeeDto MapFee(FeeRule fee) => new()
    {
        Id = fee.Id, FacilityId = fee.FacilityId, FacilityName = fee.Facility?.Name,
        Code = fee.Code, FeeType = fee.FeeType, CalculationMethod = fee.CalculationMethod,
        Amount = fee.Amount, RatePercent = fee.RatePercent, GraceDays = fee.GraceDays,
        Conditions = fee.Conditions, ValidFrom = fee.ValidFrom, ValidTo = fee.ValidTo,
        IsActive = fee.IsActive, CreatedBy = fee.CreatedBy, CreatedAt = fee.CreatedAt,
        UnitTypeId = ResolveUnitTypeId(null, fee.Conditions),
        Reason = ExtractJsonStringProperty(fee.Conditions, "reason")
    };

    private static OperationsPromotionDto MapPromotion(Promotion p) => new()
    {
        Id = p.Id, Code = p.Code, Name = p.Name, Description = p.Description,
        DiscountType = p.DiscountType, DiscountValue = p.DiscountValue, MaxDiscountAmount = p.MaxDiscountAmount,
        UsageLimit = p.UsageLimit, PerCustomerLimit = p.PerCustomerLimit, ValidFrom = p.ValidFrom, ValidTo = p.ValidTo,
        IsActive = p.IsActive, CreatedBy = p.CreatedBy, CreatedAt = p.CreatedAt,
        Rules = p.PromotionRules.OrderBy(r => r.RuleType).Select(r => new OperationsPromotionRuleDto
        { Id = r.Id, RuleType = r.RuleType, Operator = r.Operator, RuleValue = r.RuleValue }).ToList()
    };

    private async Task NotifyRateChangedAsync(FacilityRate rate, CancellationToken ct)
    {
        if (notificationService is null)
            return;

        var notifyCustomers = _notificationSettings.NotifyCustomersOnRateChange;
        var notifyInternal = _notificationSettings.NotifyInternalStaffOnPricingChange;
        if (!notifyCustomers && !notifyInternal)
            return;

        var culture = ResolveNotificationCulture();
        var effectiveFrom = rate.ValidFrom.ToString(_notificationSettings.DateFormat, culture);
        var effectiveToClause = rate.ValidTo.HasValue
            ? $" đến {rate.ValidTo.Value.ToString(_notificationSettings.DateFormat, culture)}"
            : string.Empty;

        var tokens = new Dictionary<string, string?>
        {
            ["FacilityName"] = rate.Facility?.Name ?? NotificationDefaults.SystemWideLabel,
            ["UnitTypeName"] = rate.UnitType?.Name ?? rate.UnitTypeId.ToString(CultureInfo.InvariantCulture),
            ["MonthlyRate"] = FormatMoney(rate.MonthlyRate, culture),
            ["DepositAmount"] = FormatMoney(rate.DepositAmount, culture),
            ["BookingFee"] = FormatMoney(rate.BookingFee, culture),
            ["EffectiveFrom"] = effectiveFrom,
            ["EffectiveToClause"] = effectiveToClause
        };

        var payloadData = new
        {
            rateId = rate.Id,
            facilityId = rate.FacilityId,
            facilityName = rate.Facility?.Name,
            unitTypeId = rate.UnitTypeId,
            unitTypeName = rate.UnitType?.Name,
            monthlyRate = rate.MonthlyRate,
            depositAmount = rate.DepositAmount,
            bookingFee = rate.BookingFee,
            validFrom = rate.ValidFrom,
            validTo = rate.ValidTo
        };

        if (notifyCustomers)
        {
            var customerScope = _notificationSettings.ScopeRateNotificationsToFacilityCustomersOnly
                ? rate.FacilityId
                : (long?)null;

            await notificationService.DispatchToActiveCustomersAsync(
                new NotificationDispatchRequest(
                    TemplateCode: NotificationTemplateCodes.PriceRateUpdated,
                    Tokens: tokens,
                    Data: payloadData,
                    DeduplicationKeyPrefix: $"rate-upd-{rate.Id}-{rate.ValidFrom:yyyyMMdd}-{rate.MonthlyRate:0}"),
                customerScope,
                ct);
        }

        if (notifyInternal)
        {
            var internalScope = _notificationSettings.ScopeInternalPricingNotificationsToFacilityOnly
                ? rate.FacilityId
                : (long?)null;

            await notificationService.DispatchToRolesAsync(
                new NotificationDispatchRequest(
                    TemplateCode: NotificationTemplateCodes.PriceRateUpdatedInternal,
                    Tokens: tokens,
                    Data: payloadData,
                    DeduplicationKeyPrefix: $"rate-upd-int-{rate.Id}-{rate.ValidFrom:yyyyMMdd}-{rate.MonthlyRate:0}"),
                _notificationSettings.InternalPricingNotificationRoles,
                internalScope,
                ct);
        }
    }

    private async Task NotifyFeeRuleChangedAsync(FeeRule fee, string? requestReason, CancellationToken ct)
    {
        if (notificationService is null)
            return;

        var notifyCustomers = _notificationSettings.NotifyCustomersOnFeeRuleChange;
        var notifyInternal = _notificationSettings.NotifyInternalStaffOnPricingChange;
        if (!notifyCustomers && !notifyInternal)
            return;

        var culture = ResolveNotificationCulture();
        var effectiveFrom = fee.ValidFrom.ToString(_notificationSettings.DateFormat, culture);
        var effectiveToClause = fee.ValidTo.HasValue
            ? $" đến {fee.ValidTo.Value.ToString(_notificationSettings.DateFormat, culture)}"
            : string.Empty;
        var feeValue = fee.CalculationMethod == OperationsConstants.PercentageCalculationMethod
            ? $"{fee.RatePercent ?? 0m:0.##}%"
            : FormatMoney(fee.Amount ?? 0m, culture);
        var feeLabel = await ResolveFeeDisplayLabelAsync(fee, ct);
        var scopeName = fee.Facility?.Name ?? NotificationDefaults.SystemWideLabel;
        var reason = !string.IsNullOrWhiteSpace(requestReason)
            ? requestReason.Trim()
            : ExtractJsonStringProperty(fee.Conditions, "reason") ?? fee.Code;

        var tokens = new Dictionary<string, string?>
        {
            ["FeeLabel"] = feeLabel,
            ["ScopeName"] = scopeName,
            ["FeeValue"] = feeValue,
            ["EffectiveFrom"] = effectiveFrom,
            ["EffectiveToClause"] = effectiveToClause,
            ["Reason"] = reason
        };

        var payloadData = new
        {
            feeRuleId = fee.Id,
            code = fee.Code,
            feeType = fee.FeeType,
            calculationMethod = fee.CalculationMethod,
            amount = fee.Amount,
            ratePercent = fee.RatePercent,
            facilityId = fee.FacilityId,
            unitTypeId = ResolveUnitTypeId(null, fee.Conditions),
            validFrom = fee.ValidFrom,
            validTo = fee.ValidTo,
            reason
        };

        if (notifyCustomers)
        {
            var customerScope = _notificationSettings.ScopeFeeNotificationsToFacilityCustomersOnly
                ? fee.FacilityId
                : null;

            await notificationService.DispatchToActiveCustomersAsync(
                new NotificationDispatchRequest(
                    TemplateCode: NotificationTemplateCodes.FeeRuleUpdated,
                    Tokens: tokens,
                    Data: payloadData,
                    DeduplicationKeyPrefix: $"fee-upd-{fee.Id}-{fee.ValidFrom:yyyyMMdd}-{fee.Amount ?? fee.RatePercent ?? 0m:0.##}"),
                customerScope,
                ct);
        }

        if (notifyInternal)
        {
            var internalScope = _notificationSettings.ScopeInternalPricingNotificationsToFacilityOnly
                ? fee.FacilityId
                : null;

            await notificationService.DispatchToRolesAsync(
                new NotificationDispatchRequest(
                    TemplateCode: NotificationTemplateCodes.FeeRuleUpdatedInternal,
                    Tokens: tokens,
                    Data: payloadData,
                    DeduplicationKeyPrefix: $"fee-upd-int-{fee.Id}-{fee.ValidFrom:yyyyMMdd}-{fee.Amount ?? fee.RatePercent ?? 0m:0.##}"),
                _notificationSettings.InternalPricingNotificationRoles,
                internalScope,
                ct);
        }
    }

    private async Task<string> ResolveFeeDisplayLabelAsync(FeeRule fee, CancellationToken ct)
    {
        var baseLabel = _notificationSettings.FeeTypeLabels.TryGetValue(fee.FeeType, out var configuredLabel)
            ? configuredLabel
            : (NotificationSettings.CreateDefaultFeeTypeLabels().TryGetValue(fee.FeeType, out var defaultLabel)
                ? defaultLabel
                : fee.Code);

        if (fee.FeeType == OperationsConstants.CleaningFeeType)
        {
            var unitTypeId = ResolveUnitTypeId(null, fee.Conditions);
            var unitTypeName = unitTypeId.HasValue
                ? await db.UnitTypes.AsNoTracking()
                    .Where(u => u.Id == unitTypeId.Value)
                    .Select(u => u.Name)
                    .FirstOrDefaultAsync(ct)
                : null;
            return string.IsNullOrWhiteSpace(unitTypeName) ? baseLabel : $"{baseLabel} ({unitTypeName})";
        }

        return baseLabel;
    }

    private CultureInfo ResolveNotificationCulture()
    {
        try
        {
            return CultureInfo.GetCultureInfo(_notificationSettings.CultureName);
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.InvariantCulture;
        }
    }

    private string FormatMoney(decimal value, CultureInfo culture) =>
        $"{value.ToString("N0", culture)}{_notificationSettings.CurrencySuffix}";

    private async Task NotifyPromotionLaunchedAsync(Promotion promo, CancellationToken ct)
    {
        if (notificationService == null) return;
        var notifyCustomers = _notificationSettings.NotifyCustomersOnPromotionLaunched;
        var notifyInternal = _notificationSettings.NotifyInternalStaffOnPromotionChange;
        if (!notifyCustomers && !notifyInternal) return;

        var culture = ResolveNotificationCulture();
        var discountTypeNorm = (promo.DiscountType ?? string.Empty).Trim().ToLowerInvariant();
        var discountDisplay = discountTypeNorm switch
        {
            PromotionDiscountTypeConstants.Percentage => $"{promo.DiscountValue.ToString("0.##", culture)}%",
            PromotionDiscountTypeConstants.FreeDays => $"tặng {promo.DiscountValue.ToString("0.##", culture)} ngày thuê miễn phí",
            _ => FormatMoney(promo.DiscountValue, culture)
        };

        var facilityRule = promo.PromotionRules
            .FirstOrDefault(r => string.Equals(r.RuleType, PromotionRuleTypeConstants.Facility, StringComparison.OrdinalIgnoreCase)
                              && string.Equals(r.Operator, OperationsConstants.EqualOperator, StringComparison.OrdinalIgnoreCase));
        long? scopeFacilityId = long.TryParse(facilityRule?.RuleValue, out var parsedFacId) && parsedFacId > 0
            ? parsedFacId
            : null;

        var scopeLabel = NotificationDefaults.SystemWideLabel;
        if (scopeFacilityId.HasValue)
        {
            var facilityName = await db.Facilities
                .AsNoTracking()
                .Where(f => f.Id == scopeFacilityId.Value)
                .Select(f => f.Name)
                .FirstOrDefaultAsync(ct);
            if (!string.IsNullOrWhiteSpace(facilityName))
            {
                scopeLabel = facilityName;
            }
        }

        var tokens = new Dictionary<string, string?>
        {
            ["PromoCode"] = promo.Code,
            ["PromoName"] = promo.Name,
            ["DiscountDisplay"] = discountDisplay,
            ["ScopeLabel"] = scopeLabel,
            ["ValidFrom"] = _notificationSettings.FormatDate(promo.ValidFrom),
            ["ValidTo"] = _notificationSettings.FormatDate(promo.ValidTo)
        };

        var payloadData = new
        {
            promotionId = promo.Id,
            promoCode = promo.Code,
            discountType = promo.DiscountType,
            discountValue = promo.DiscountValue,
            scopeFacilityId,
            scopeLabel,
            validFrom = promo.ValidFrom,
            validTo = promo.ValidTo
        };

        if (notifyCustomers)
        {
            var customerScope = _notificationSettings.ScopePromotionNotificationsToFacilityCustomersOnly
                ? scopeFacilityId
                : null;
            await notificationService.DispatchToActiveCustomersAsync(
                new NotificationDispatchRequest(
                    TemplateCode: NotificationTemplateCodes.PromotionLaunched,
                    Tokens: tokens,
                    Data: payloadData,
                    DeduplicationKeyPrefix: $"promo-launch-{promo.Id}-{promo.ValidFrom:yyyyMMdd}"),
                customerScope,
                ct);
        }

        if (notifyInternal)
        {
            var internalScope = _notificationSettings.ScopeInternalPricingNotificationsToFacilityOnly
                ? scopeFacilityId
                : null;
            await notificationService.DispatchToRolesAsync(
                new NotificationDispatchRequest(
                    TemplateCode: NotificationTemplateCodes.PromotionLaunchedInternal,
                    Tokens: tokens,
                    Data: payloadData,
                    DeduplicationKeyPrefix: $"promo-launch-int-{promo.Id}-{promo.ValidFrom:yyyyMMdd}"),
                _notificationSettings.InternalPricingNotificationRoles,
                internalScope,
                ct);
        }
    }

    private static OperationsFacilityDto MapFacility(Facility f) => new()
    {
        Id = f.Id, Code = f.Code, Name = f.Name, AddressLine = f.AddressLine, City = f.City,
        Ward = f.Ward, District = f.District, Latitude = f.Latitude, Longitude = f.Longitude,
        Timezone = f.Timezone, OpeningTime = f.OpeningTime, ClosingTime = f.ClosingTime,
        Status = f.Status, CreatedAt = f.CreatedAt, UpdatedAt = f.UpdatedAt
    };
}
