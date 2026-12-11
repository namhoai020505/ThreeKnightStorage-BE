using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Contracts.Common;
using ThreeKnightStorage.Contracts.Operations;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Enums;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Common;

namespace ThreeKnightStorage.Infrastructure.Services;

public sealed partial class BusinessOperationsService
{
    public async Task<PagedResult<OperationsPolicyDto>> GetPoliciesAsync(
        OperationsPolicyQueryParameters query,
        CancellationToken ct = default)
    {
        var rows = db.PolicyVersions.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(query.PolicyType))
        {
            var policyType = query.PolicyType.Trim().ToLowerInvariant();
            rows = rows.Where(p => p.PolicyType == policyType);
        }

        if (query.EffectiveOn.HasValue)
        {
            var eff = query.EffectiveOn.Value;
            rows = rows.Where(p => p.ValidFrom <= eff && (p.ValidTo == null || p.ValidTo > eff));
        }

        return await PageAsync(
            rows.OrderBy(p => p.PolicyType).ThenByDescending(p => p.ValidFrom).ThenByDescending(p => p.Id),
            query.PageNumber,
            query.PageSize,
            MapPolicy,
            ct);
    }

    public async Task<OperationsPolicyDto> CreatePolicyAsync(
        OperationsCreatePolicyRequest request,
        long actorUserId,
        CancellationToken ct = default)
    {
        Validate(request);
        await EnsureActorAsync(actorUserId, ct);

        var policyType = request.PolicyType.Trim().ToLowerInvariant();
        if (!OperationsConstants.SupportedPolicyTypes.Contains(policyType, StringComparer.OrdinalIgnoreCase))
            throw AppException.FromError(OperationsErrors.InvalidPolicyType);

        if (request.ValidTo.HasValue && request.ValidTo.Value <= request.ValidFrom)
            throw AppException.FromError(OperationsErrors.InvalidDates);

        var normalizedJson = ValidateAndNormalizeJsonObject(request.Content, OperationsErrors.InvalidPolicyContent);
        var version = request.Version.Trim();

        var duplicateVersion = await db.PolicyVersions.AnyAsync(
            p => p.PolicyType == policyType && p.Version == version, ct);
        if (duplicateVersion)
            throw AppException.FromError(OperationsErrors.DuplicatePolicyVersion);

        var overlapping = await db.PolicyVersions.AnyAsync(
            p => p.PolicyType == policyType
              && (p.ValidTo == null || request.ValidFrom < p.ValidTo)
              && (request.ValidTo == null || p.ValidFrom < request.ValidTo), ct);
        if (overlapping)
            throw AppException.FromError(OperationsErrors.PolicyPeriodOverlaps);

        var policy = new PolicyVersion
        {
            PolicyType = policyType,
            Version = version,
            Content = normalizedJson,
            ValidFrom = request.ValidFrom,
            ValidTo = request.ValidTo,
            CreatedBy = actorUserId,
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.PolicyVersions.Add(policy);
        await SaveWithAuditAsync(actorUserId, nameof(PolicyVersion), $"{policyType}:{version}", null, MapPolicy(policy), ct);

        await NotifyPolicyPublishedAsync(policy, request.NotifyCustomers, ct);
        return MapPolicy(policy);
    }

    private static readonly JsonSerializerOptions PolicyContentJsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public async Task<OperationsTransferLimitsOverviewDto> GetTransferLimitsAsync(
        DateOnly? effectiveOn = null,
        CancellationToken ct = default)
    {
        var tz = TimeZoneHelper.ResolveTimeZone(_rentalSettings.DefaultTimezone);
        var queryDate = effectiveOn ?? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, tz).DateTime);

        var allVersions = await db.PolicyVersions
            .AsNoTracking()
            .Where(p => p.PolicyType == OperationsConstants.PolicyTypeTransfer)
            .OrderByDescending(p => p.ValidFrom)
            .ThenByDescending(p => p.Id)
            .ToListAsync(ct);

        var activeRow = allVersions.FirstOrDefault(p => p.ValidFrom <= queryDate && (p.ValidTo == null || p.ValidTo > queryDate));
        var active = activeRow is null
            ? TransferPolicyLimitsResolver.FromSettings(_rentalSettings)
            : TransferPolicyLimitsResolver.ParsePolicy(activeRow, _rentalSettings);

        var versionDtos = allVersions.Select(p =>
        {
            var parsed = TransferPolicyLimitsResolver.ParsePolicy(p, _rentalSettings);
            return new OperationsTransferLimitVersionDto(
                Id: p.Id,
                Version: p.Version,
                ValidFrom: p.ValidFrom,
                ValidTo: p.ValidTo,
                MaxTransfersPerAgreement: parsed.MaxTransfersPerAgreement,
                MaxTransferReschedules: parsed.MaxTransferReschedules,
                MaxTransferTransitDays: parsed.MaxTransferTransitDays,
                TransferRescheduleCutoffHours: parsed.TransferRescheduleCutoffHours,
                Reason: parsed.Reason,
                CreatedBy: p.CreatedBy,
                CreatedAt: p.CreatedAt);
        }).ToList();

        var prefix = $"{OperationsConstants.PolicyTypeTransfer}:";
        var auditRows = await db.AuditLogs
            .AsNoTracking()
            .Include(a => a.ActorUser)
            .Where(a => a.EntityType == nameof(PolicyVersion) && a.EntityId.StartsWith(prefix))
            .OrderByDescending(a => a.OccurredAt)
            .ThenByDescending(a => a.Id)
            .Take(50)
            .ToListAsync(ct);

        var auditDtos = auditRows.Select(a => new OperationsTransferLimitAuditEntryDto(
            AuditLogId: a.Id,
            EntityId: a.EntityId,
            Action: a.Action,
            ActorUserId: a.ActorUserId,
            ActorEmail: a.ActorUser?.Email,
            Reason: ExtractJsonStringProperty(a.NewValues, "reason")
                    ?? ExtractJsonStringProperty(a.NewValues, "Reason"),
            OccurredAt: a.OccurredAt,
            OldValues: a.OldValues,
            NewValues: a.NewValues)).ToList();

        return new OperationsTransferLimitsOverviewDto(
            EffectiveOn: queryDate,
            Source: active.Source,
            ActivePolicyVersionId: active.PolicyVersionId,
            ActiveVersion: active.Version,
            ValidFrom: active.ValidFrom,
            ValidTo: active.ValidTo,
            MaxTransfersPerAgreement: active.MaxTransfersPerAgreement,
            MaxTransferReschedules: active.MaxTransferReschedules,
            MaxTransferTransitDays: active.MaxTransferTransitDays,
            TransferRescheduleCutoffHours: active.TransferRescheduleCutoffHours,
            LastUpdatedReason: active.Reason,
            Versions: versionDtos,
            AuditHistory: auditDtos);
    }

    public async Task<OperationsTransferLimitsOverviewDto> UpsertTransferLimitsAsync(
        OperationsUpsertTransferLimitsRequest request,
        long actorUserId,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        await EnsureActorAsync(actorUserId, ct);

        var reason = request.Reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > OperationsConstants.MaxTextLength)
            throw AppException.FromError(OperationsErrors.TransferLimitReasonRequired);

        var tz = TimeZoneHelper.ResolveTimeZone(_rentalSettings.DefaultTimezone);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, tz).DateTime);
        var validFrom = request.ValidFrom ?? today;
        var validTo = request.ValidTo;

        if (validTo.HasValue && validTo.Value <= validFrom)
            throw AppException.FromError(OperationsErrors.InvalidDates);

        var baseline = await TransferPolicyLimitsResolver.ResolveEffectiveAsync(db, _rentalSettings, validFrom, ct);

        var maxTransfers = request.MaxTransfersPerAgreement;
        var maxReschedules = request.MaxTransferReschedules ?? baseline.MaxTransferReschedules;
        var maxTransitDays = request.MaxTransferTransitDays ?? baseline.MaxTransferTransitDays;
        var cutoffHours = request.TransferRescheduleCutoffHours ?? baseline.TransferRescheduleCutoffHours;

        if (maxTransfers is < TransferLimitsPolicyConstants.MinTransfersPerAgreement or > TransferLimitsPolicyConstants.MaxTransfersPerAgreementUpperBound ||
            maxReschedules is < TransferLimitsPolicyConstants.MinTransferReschedules or > TransferLimitsPolicyConstants.MaxTransferReschedulesUpperBound ||
            maxTransitDays is < TransferLimitsPolicyConstants.MinTransferTransitDays or > TransferLimitsPolicyConstants.MaxTransferTransitDaysUpperBound ||
            cutoffHours is < TransferLimitsPolicyConstants.MinRescheduleCutoffHours or > TransferLimitsPolicyConstants.MaxRescheduleCutoffHoursUpperBound)
        {
            throw AppException.FromError(OperationsErrors.InvalidTransferLimitValue);
        }

        var contentPayload = new Dictionary<string, object?>
        {
            [TransferLimitsPolicyConstants.JsonKeyMaxTransfers] = maxTransfers,
            [TransferLimitsPolicyConstants.JsonKeyMaxReschedules] = maxReschedules,
            [TransferLimitsPolicyConstants.JsonKeyMaxTransitDays] = maxTransitDays,
            [TransferLimitsPolicyConstants.JsonKeyRescheduleCutoffHours] = cutoffHours,
            [TransferLimitsPolicyConstants.JsonKeyReason] = reason
        };
        var contentJson = JsonSerializer.Serialize(contentPayload, PolicyContentJsonOptions);

        var existingSameStart = await db.PolicyVersions
            .FirstOrDefaultAsync(p => p.PolicyType == OperationsConstants.PolicyTypeTransfer && p.ValidFrom == validFrom, ct);

        // Find any earlier covering row (ValidFrom < validFrom) that can be closed cleanly at validFrom.
        var priorCovering = existingSameStart is null
            ? await db.PolicyVersions
                .FirstOrDefaultAsync(p => p.PolicyType == OperationsConstants.PolicyTypeTransfer
                                       && p.ValidFrom < validFrom
                                       && (p.ValidTo == null || p.ValidTo > validFrom), ct)
            : null;

        var excludedIds = new List<long>();
        if (existingSameStart is not null) excludedIds.Add(existingSameStart.Id);
        if (priorCovering is not null) excludedIds.Add(priorCovering.Id);

        var conflictingOverlap = await db.PolicyVersions.AnyAsync(
            p => p.PolicyType == OperationsConstants.PolicyTypeTransfer
              && !excludedIds.Contains(p.Id)
              && (p.ValidTo == null || validFrom < p.ValidTo)
              && (validTo == null || p.ValidFrom < validTo), ct);

        if (conflictingOverlap)
            throw AppException.FromError(OperationsErrors.PolicyPeriodOverlaps);

        var now = DateTimeOffset.UtcNow;
        var isRelational = db.Database.IsRelational();
        await using var tx = isRelational ? await db.Database.BeginTransactionAsync(ct) : null;

        PolicyVersion savedPolicy;
        try
        {
            string? oldAuditJson;
            string action;

            if (existingSameStart is not null)
            {
                oldAuditJson = JsonSerializer.Serialize(new
                {
                    existingSameStart.Id,
                    existingSameStart.Version,
                    existingSameStart.ValidFrom,
                    existingSameStart.ValidTo,
                    limits = TransferPolicyLimitsResolver.ParsePolicy(existingSameStart, _rentalSettings)
                }, PolicyContentJsonOptions);

                existingSameStart.Content = contentJson;
                existingSameStart.ValidTo = validTo;
                savedPolicy = existingSameStart;
                action = AuditActionConstants.Update;
            }
            else
            {
                if (priorCovering is not null)
                {
                    oldAuditJson = JsonSerializer.Serialize(new
                    {
                        supersededPolicyId = priorCovering.Id,
                        supersededVersion = priorCovering.Version,
                        previousValidTo = priorCovering.ValidTo,
                        limits = TransferPolicyLimitsResolver.ParsePolicy(priorCovering, _rentalSettings)
                    }, PolicyContentJsonOptions);

                    // Save truncated ValidTo first so SQL Server trg_policy_version_no_overlap sees non-overlapping ranges.
                    priorCovering.ValidTo = validFrom;
                    await db.SaveChangesAsync(ct);
                }
                else
                {
                    oldAuditJson = JsonSerializer.Serialize(new { limits = baseline }, PolicyContentJsonOptions);
                }

                var versionCode = await GenerateUniqueTransferLimitVersionAsync(validFrom, ct);
                savedPolicy = new PolicyVersion
                {
                    PolicyType = OperationsConstants.PolicyTypeTransfer,
                    Version = versionCode,
                    Content = contentJson,
                    ValidFrom = validFrom,
                    ValidTo = validTo,
                    CreatedBy = actorUserId,
                    CreatedAt = now
                };
                db.PolicyVersions.Add(savedPolicy);
                action = AuditActionConstants.Create;
            }

            var newAuditJson = JsonSerializer.Serialize(new
            {
                savedPolicy.Version,
                savedPolicy.ValidFrom,
                savedPolicy.ValidTo,
                maxTransfersPerAgreement = maxTransfers,
                maxTransferReschedules = maxReschedules,
                maxTransferTransitDays = maxTransitDays,
                transferRescheduleCutoffHours = cutoffHours,
                reason
            }, PolicyContentJsonOptions);

            db.AuditLogs.Add(new AuditLog
            {
                ActorUserId = actorUserId,
                ActorRole = RoleConstants.BusinessOperationsManager,
                EntitySchema = AdminConstants.DefaultAuditSchema,
                EntityType = nameof(PolicyVersion),
                EntityId = $"{OperationsConstants.PolicyTypeTransfer}:{savedPolicy.Version}",
                Action = action,
                OldValues = oldAuditJson,
                NewValues = newAuditJson,
                OccurredAt = now
            });

            await db.SaveChangesAsync(ct);
            if (tx is not null)
                await tx.CommitAsync(ct);
        }
        catch
        {
            if (tx is not null)
                await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            throw;
        }

        await NotifyPolicyPublishedAsync(savedPolicy, request.NotifyCustomers, ct);
        return await GetTransferLimitsAsync(validFrom, ct);
    }

    private async Task<string> GenerateUniqueTransferLimitVersionAsync(DateOnly validFrom, CancellationToken ct)
    {
        var baseVersion = $"{TransferLimitsPolicyConstants.VersionPrefix}{validFrom:yyyyMMdd}";
        var candidate = baseVersion;
        var suffix = 2;

        while (await db.PolicyVersions.AsNoTracking().AnyAsync(
                   p => p.PolicyType == OperationsConstants.PolicyTypeTransfer && p.Version == candidate, ct))
        {
            candidate = $"{baseVersion}-v{suffix++}";
        }

        return candidate;
    }

    public async Task<PagedResult<OperationsPriceRangeDto>> GetPriceRangesAsync(
        OperationsPriceRangeQueryParameters query,
        CancellationToken ct = default)
    {
        var rows = db.PriceRanges.AsNoTracking().Include(r => r.UnitType).AsQueryable();

        if (query.UnitTypeId.HasValue)
            rows = rows.Where(r => r.UnitTypeId == query.UnitTypeId.Value);

        if (query.EffectiveOn.HasValue)
        {
            var eff = query.EffectiveOn.Value;
            rows = rows.Where(r => r.ValidFrom <= eff && (r.ValidTo == null || r.ValidTo > eff));
        }

        return await PageAsync(
            rows.OrderBy(r => r.UnitTypeId).ThenByDescending(r => r.ValidFrom).ThenByDescending(r => r.Id),
            query.PageNumber,
            query.PageSize,
            MapPriceRange,
            ct);
    }

    public async Task<OperationsPriceRangeDto> UpsertPriceRangeAsync(
        OperationsUpsertPriceRangeRequest request,
        long actorUserId,
        CancellationToken ct = default)
    {
        Validate(request);
        await EnsureActorAsync(actorUserId, ct);

        if (request.MaxMonthlyRate < request.MinMonthlyRate)
            throw AppException.FromError(OperationsErrors.InvalidPriceRange);

        if (request.ValidTo.HasValue && request.ValidTo.Value <= request.ValidFrom)
            throw AppException.FromError(OperationsErrors.InvalidDates);

        var unitType = await db.UnitTypes.FirstOrDefaultAsync(t => t.Id == request.UnitTypeId && t.IsActive, ct)
            ?? throw AppException.FromError(OperationsErrors.UnitTypeNotFound);

        var existing = request.Id.HasValue
            ? await db.PriceRanges.FirstOrDefaultAsync(r => r.Id == request.Id.Value, ct)
            : await db.PriceRanges.FirstOrDefaultAsync(r => r.UnitTypeId == request.UnitTypeId && r.ValidFrom == request.ValidFrom, ct);

        if (request.Id.HasValue && existing is null)
            throw AppException.FromError(OperationsErrors.PriceRangeNotFound);

        var unchanged = existing is not null
            && existing.UnitTypeId == request.UnitTypeId
            && existing.MinMonthlyRate == request.MinMonthlyRate
            && existing.MaxMonthlyRate == request.MaxMonthlyRate
            && existing.ValidFrom == request.ValidFrom
            && existing.ValidTo == request.ValidTo;
        if (unchanged)
        {
            existing!.UnitType = unitType;
            return MapPriceRange(existing);
        }

        var currentId = existing?.Id ?? 0;
        var overlaps = await db.PriceRanges.AnyAsync(
            p => p.Id != currentId
              && p.UnitTypeId == request.UnitTypeId
              && (p.ValidTo == null || request.ValidFrom < p.ValidTo)
              && (request.ValidTo == null || p.ValidFrom < request.ValidTo), ct);
        if (overlaps)
            throw AppException.FromError(OperationsErrors.PriceRangeOverlap);

        var isPricingChanged = existing is null
            || existing.MinMonthlyRate != request.MinMonthlyRate
            || existing.MaxMonthlyRate != request.MaxMonthlyRate
            || existing.ValidFrom != request.ValidFrom;

        var old = existing is null ? null : JsonSerializer.Serialize(MapPriceRange(existing));
        var range = existing ?? new PriceRange { CreatedAt = DateTimeOffset.UtcNow, CreatedBy = actorUserId };
        range.UnitTypeId = unitType.Id;
        range.UnitType = unitType;
        range.MinMonthlyRate = request.MinMonthlyRate;
        range.MaxMonthlyRate = request.MaxMonthlyRate;
        range.ValidFrom = request.ValidFrom;
        range.ValidTo = request.ValidTo;

        if (existing is null)
            db.PriceRanges.Add(range);

        await SaveWithAuditAsync(actorUserId, nameof(PriceRange), existing?.Id.ToString() ?? $"{range.UnitTypeId}:{range.ValidFrom:yyyy-MM-dd}", old, MapPriceRange(range), ct);

        if (isPricingChanged)
            await NotifyPriceRangeChangedAsync(range, ct);

        return MapPriceRange(range);
    }

    public async Task<OperationsSystemReportDto> GetSystemReportAsync(
        OperationsSystemReportQueryParameters query,
        CancellationToken ct = default)
    {
        if (query.FromDate.HasValue && query.ToDate.HasValue && query.ToDate.Value < query.FromDate.Value)
            throw AppException.FromError(OperationsErrors.InvalidDates);

        var facilitiesQuery = db.Facilities.AsNoTracking().AsQueryable();
        if (query.FacilityId.HasValue)
            facilitiesQuery = facilitiesQuery.Where(f => f.Id == query.FacilityId.Value);
        var facilities = await facilitiesQuery.OrderBy(f => f.Id).ToListAsync(ct);

        var unitsQuery = db.StorageUnits.AsNoTracking().Include(u => u.UnitType).AsQueryable();
        if (query.FacilityId.HasValue)
            unitsQuery = unitsQuery.Where(u => u.FacilityId == query.FacilityId.Value);
        if (query.UnitTypeId.HasValue)
            unitsQuery = unitsQuery.Where(u => u.UnitTypeId == query.UnitTypeId.Value);
        var units = await unitsQuery.ToListAsync(ct);

        var agreementsQuery = db.RentalAgreements.AsNoTracking()
            .Include(a => a.Reservation)
            .Include(a => a.UnitAllocations).ThenInclude(ua => ua.StorageUnit)
            .AsQueryable();
        if (query.FacilityId.HasValue)
            agreementsQuery = agreementsQuery.Where(a => a.FacilityId == query.FacilityId.Value);
        if (!string.IsNullOrWhiteSpace(query.RentalStatus))
        {
            var statusFilter = query.RentalStatus.Trim().ToLowerInvariant();
            agreementsQuery = agreementsQuery.Where(a => a.Status.ToLower() == statusFilter);
        }
        if (query.FromDate.HasValue)
            agreementsQuery = agreementsQuery.Where(a => a.StartDate >= query.FromDate.Value);
        if (query.ToDate.HasValue)
            agreementsQuery = agreementsQuery.Where(a => a.StartDate <= query.ToDate.Value);
        var loadedAgreements = await agreementsQuery.ToListAsync(ct);

        static long? ResolveAgreementUnitTypeId(RentalAgreement? agreement)
        {
            if (agreement == null) return null;
            var activeUnitType = agreement.UnitAllocations
                .OrderByDescending(ua => ua.Status == AllocationStatusConstants.Active)
                .ThenByDescending(ua => ua.Id)
                .Select(ua => (long?)ua.StorageUnit?.UnitTypeId)
                .FirstOrDefault(id => id.HasValue);
            return activeUnitType ?? agreement.Reservation?.UnitTypeId;
        }

        var agreements = query.UnitTypeId.HasValue
            ? loadedAgreements.Where(a => ResolveAgreementUnitTypeId(a) == query.UnitTypeId.Value).ToList()
            : loadedAgreements;

        var paymentsQuery = db.Payments.AsNoTracking()
            .Include(p => p.TargetInvoice).ThenInclude(i => i.Agreement).ThenInclude(a => a!.Reservation)
            .Include(p => p.TargetInvoice).ThenInclude(i => i.Agreement).ThenInclude(a => a!.UnitAllocations).ThenInclude(ua => ua.StorageUnit)
            .Include(p => p.TargetInvoice).ThenInclude(i => i.Reservation)
            .Where(p => p.Status == PaymentConstants.StatusSucceeded);

        if (query.FromDate.HasValue)
        {
            var fromUtc = new DateTimeOffset(query.FromDate.Value.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            paymentsQuery = paymentsQuery.Where(p => (p.PaidAt ?? p.CreatedAt) >= fromUtc);
        }
        if (query.ToDate.HasValue)
        {
            var toExclusiveUtc = new DateTimeOffset(query.ToDate.Value.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            paymentsQuery = paymentsQuery.Where(p => (p.PaidAt ?? p.CreatedAt) < toExclusiveUtc);
        }

        var payments = await paymentsQuery.ToListAsync(ct);
        var scopedPayments = payments.Where(p =>
        {
            var facId = p.TargetInvoice?.Agreement?.FacilityId ?? p.TargetInvoice?.Reservation?.FacilityId;
            var utId = ResolveAgreementUnitTypeId(p.TargetInvoice?.Agreement) ?? p.TargetInvoice?.Reservation?.UnitTypeId;
            if (query.FacilityId.HasValue && facId != query.FacilityId.Value) return false;
            if (query.UnitTypeId.HasValue && utId != query.UnitTypeId.Value) return false;
            return true;
        }).ToList();

        var activeStatuses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            RentalAgreementStatusConstants.Active,
            RentalAgreementStatusConstants.ExpiringSoon,
            ContractStatus.Extended.ToDbValue(),
            RentalAgreementStatusConstants.Overdue
        };

        var facilityPerf = facilities.Select(f =>
        {
            var fUnits = units.Where(u => u.FacilityId == f.Id).ToList();
            var fTotal = fUnits.Count;
            var fAvailable = fUnits.Count(u => u.PhysicalStatus == StorageUnitStatusConstants.Available);
            var fOccupied = fUnits.Count(u => u.PhysicalStatus == StorageUnitStatusConstants.Occupied);
            var fMaint = fUnits.Count(u => u.PhysicalStatus == StorageUnitStatusConstants.Maintenance
                                        || u.PhysicalStatus == StorageUnitStatusConstants.Damaged
                                        || u.PhysicalStatus == StorageUnitStatusConstants.Cleaning);
            var fAgreements = agreements.Where(a => a.FacilityId == f.Id).ToList();
            var fRevenue = scopedPayments
                .Where(p => (p.TargetInvoice?.Agreement?.FacilityId ?? p.TargetInvoice?.Reservation?.FacilityId) == f.Id)
                .Sum(p => p.Amount);

            return new OperationsFacilityPerformanceDto
            {
                FacilityId = f.Id,
                FacilityCode = f.Code,
                FacilityName = f.Name,
                Status = f.Status,
                TotalUnits = fTotal,
                AvailableUnits = fAvailable,
                OccupiedUnits = fOccupied,
                MaintenanceUnits = fMaint,
                OccupancyRatePercent = fTotal > 0 ? Math.Round(fOccupied * 100m / fTotal, 2) : 0m,
                ActiveAgreements = fAgreements.Count(a => activeStatuses.Contains(a.Status)),
                OverdueAgreements = fAgreements.Count(a => string.Equals(a.Status, RentalAgreementStatusConstants.Overdue, StringComparison.OrdinalIgnoreCase)),
                Revenue = fRevenue
            };
        }).ToList();

        var unitTypesQuery = db.UnitTypes.AsNoTracking().AsQueryable();
        if (query.UnitTypeId.HasValue)
            unitTypesQuery = unitTypesQuery.Where(t => t.Id == query.UnitTypeId.Value);
        var unitTypes = await unitTypesQuery.OrderBy(t => t.Id).ToListAsync(ct);

        var unitTypeBreakdown = unitTypes.Select(ut =>
        {
            var utUnits = units.Where(u => u.UnitTypeId == ut.Id).ToList();
            var utTotal = utUnits.Count;
            var utOccupied = utUnits.Count(u => u.PhysicalStatus == StorageUnitStatusConstants.Occupied);
            var utAgreements = agreements.Count(a => ResolveAgreementUnitTypeId(a) == ut.Id);
            var utRevenue = scopedPayments
                .Where(p => (ResolveAgreementUnitTypeId(p.TargetInvoice?.Agreement) ?? p.TargetInvoice?.Reservation?.UnitTypeId) == ut.Id)
                .Sum(p => p.Amount);

            return new OperationsUnitTypeReportDto
            {
                UnitTypeId = ut.Id,
                UnitTypeCode = ut.Code,
                UnitTypeName = ut.Name,
                TotalUnits = utTotal,
                OccupiedUnits = utOccupied,
                OccupancyRatePercent = utTotal > 0 ? Math.Round(utOccupied * 100m / utTotal, 2) : 0m,
                AgreementCount = utAgreements,
                Revenue = utRevenue
            };
        }).Where(x => x.TotalUnits > 0 || x.AgreementCount > 0 || x.Revenue > 0).ToList();

        var rentalStatusBreakdown = agreements
            .GroupBy(a => a.Status, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .Select(g => new OperationsRentalStatusReportDto { Status = g.Key, Count = g.Count() })
            .ToList();

        var totalUnits = units.Count;
        var occupiedUnits = units.Count(u => u.PhysicalStatus == StorageUnitStatusConstants.Occupied);
        var availableUnits = units.Count(u => u.PhysicalStatus == StorageUnitStatusConstants.Available);
        var maintenanceUnits = units.Count(u => u.PhysicalStatus == StorageUnitStatusConstants.Maintenance
                                             || u.PhysicalStatus == StorageUnitStatusConstants.Damaged
                                             || u.PhysicalStatus == StorageUnitStatusConstants.Cleaning);

        return new OperationsSystemReportDto
        {
            GeneratedAt = DateTimeOffset.UtcNow,
            FromDate = query.FromDate,
            ToDate = query.ToDate,
            TotalRevenue = scopedPayments.Sum(p => p.Amount),
            TotalUnits = totalUnits,
            AvailableUnits = availableUnits,
            OccupiedUnits = occupiedUnits,
            MaintenanceUnits = maintenanceUnits,
            OverallOccupancyRatePercent = totalUnits > 0 ? Math.Round(occupiedUnits * 100m / totalUnits, 2) : 0m,
            TotalAgreements = agreements.Count,
            OverdueAgreements = agreements.Count(a => string.Equals(a.Status, RentalAgreementStatusConstants.Overdue, StringComparison.OrdinalIgnoreCase)),
            FacilityPerformance = facilityPerf,
            UnitTypeBreakdown = unitTypeBreakdown,
            RentalStatusBreakdown = rentalStatusBreakdown
        };
    }

    public async Task<OperationsReportExportResult> ExportSystemReportCsvAsync(
        OperationsSystemReportQueryParameters query,
        CancellationToken ct = default)
    {
        var report = await GetSystemReportAsync(query, ct);
        var sb = new StringBuilder();

        sb.AppendLine("Section,Code,Name,Status,TotalUnits,AvailableUnits,OccupiedUnits,MaintenanceUnits,OccupancyRatePercent,ActiveOrTotalAgreements,OverdueAgreements,Revenue");
        foreach (var f in report.FacilityPerformance)
        {
            sb.AppendLine(string.Join(",",
                Csv("Facility"),
                Csv(f.FacilityCode),
                Csv(f.FacilityName),
                Csv(f.Status),
                f.TotalUnits.ToString(CultureInfo.InvariantCulture),
                f.AvailableUnits.ToString(CultureInfo.InvariantCulture),
                f.OccupiedUnits.ToString(CultureInfo.InvariantCulture),
                f.MaintenanceUnits.ToString(CultureInfo.InvariantCulture),
                f.OccupancyRatePercent.ToString("0.##", CultureInfo.InvariantCulture),
                f.ActiveAgreements.ToString(CultureInfo.InvariantCulture),
                f.OverdueAgreements.ToString(CultureInfo.InvariantCulture),
                f.Revenue.ToString("0.##", CultureInfo.InvariantCulture)));
        }

        foreach (var ut in report.UnitTypeBreakdown)
        {
            sb.AppendLine(string.Join(",",
                Csv("UnitType"),
                Csv(ut.UnitTypeCode),
                Csv(ut.UnitTypeName),
                string.Empty,
                ut.TotalUnits.ToString(CultureInfo.InvariantCulture),
                string.Empty,
                ut.OccupiedUnits.ToString(CultureInfo.InvariantCulture),
                string.Empty,
                ut.OccupancyRatePercent.ToString("0.##", CultureInfo.InvariantCulture),
                ut.AgreementCount.ToString(CultureInfo.InvariantCulture),
                string.Empty,
                ut.Revenue.ToString("0.##", CultureInfo.InvariantCulture)));
        }

        foreach (var rs in report.RentalStatusBreakdown)
        {
            sb.AppendLine(string.Join(",",
                Csv("RentalStatus"),
                Csv(rs.Status),
                Csv(rs.Status),
                Csv(rs.Status),
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                rs.Count.ToString(CultureInfo.InvariantCulture),
                string.Empty,
                string.Empty));
        }

        var utf8Bom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        var bytes = utf8Bom.GetBytes(sb.ToString());
        var fileName = $"{OperationsConstants.ReportFileNamePrefix}-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}.csv";
        return new OperationsReportExportResult(fileName, OperationsConstants.ReportCsvContentType, bytes);
    }

    private async Task NotifyPriceRangeChangedAsync(PriceRange range, CancellationToken ct)
    {
        if (notificationService is null || !_notificationSettings.NotifyInternalStaffOnPricingChange)
            return;

        var culture = ResolveNotificationCulture();
        var effectiveFrom = range.ValidFrom.ToString(_notificationSettings.DateFormat, culture);
        var effectiveToClause = range.ValidTo.HasValue
            ? $" đến {range.ValidTo.Value.ToString(_notificationSettings.DateFormat, culture)}"
            : string.Empty;

        await notificationService.DispatchToRolesAsync(
            new NotificationDispatchRequest(
                TemplateCode: NotificationTemplateCodes.PriceRangeUpdatedInternal,
                Tokens: new Dictionary<string, string?>
                {
                    ["UnitTypeName"] = range.UnitType?.Name ?? range.UnitTypeId.ToString(CultureInfo.InvariantCulture),
                    ["MinMonthlyRate"] = FormatMoney(range.MinMonthlyRate, culture),
                    ["MaxMonthlyRate"] = FormatMoney(range.MaxMonthlyRate, culture),
                    ["EffectiveFrom"] = effectiveFrom,
                    ["EffectiveToClause"] = effectiveToClause
                },
                Data: new
                {
                    priceRangeId = range.Id,
                    unitTypeId = range.UnitTypeId,
                    unitTypeName = range.UnitType?.Name,
                    minMonthlyRate = range.MinMonthlyRate,
                    maxMonthlyRate = range.MaxMonthlyRate,
                    validFrom = range.ValidFrom,
                    validTo = range.ValidTo
                },
                DeduplicationKeyPrefix: $"pricerange-upd-{range.Id}-{range.ValidFrom:yyyyMMdd}-{range.MinMonthlyRate:0}-{range.MaxMonthlyRate:0}"),
            _notificationSettings.InternalPricingNotificationRoles,
            scopeFacilityId: null,
            ct);
    }

    private async Task NotifyPolicyPublishedAsync(PolicyVersion policy, bool notifyCustomers, CancellationToken ct)
    {
        if (notificationService is null)
            return;

        var culture = ResolveNotificationCulture();
        var effectiveFrom = policy.ValidFrom.ToString(_notificationSettings.DateFormat, culture);
        var effectiveToClause = policy.ValidTo.HasValue
            ? $" đến {policy.ValidTo.Value.ToString(_notificationSettings.DateFormat, culture)}"
            : string.Empty;

        var policyLabel = _notificationSettings.PolicyTypeLabels.TryGetValue(policy.PolicyType, out var configuredLabel)
            ? configuredLabel
            : (NotificationSettings.CreateDefaultPolicyTypeLabels().TryGetValue(policy.PolicyType, out var defaultLabel)
                ? defaultLabel
                : policy.PolicyType);

        var tokens = new Dictionary<string, string?>
        {
            ["PolicyLabel"] = policyLabel,
            ["Version"] = policy.Version,
            ["EffectiveFrom"] = effectiveFrom,
            ["EffectiveToClause"] = effectiveToClause
        };

        var payloadData = new
        {
            policyId = policy.Id,
            policyType = policy.PolicyType,
            version = policy.Version,
            validFrom = policy.ValidFrom,
            validTo = policy.ValidTo
        };

        if (notifyCustomers && _notificationSettings.NotifyCustomersOnPolicyPublished)
        {
            await notificationService.DispatchToActiveCustomersAsync(
                new NotificationDispatchRequest(
                    TemplateCode: NotificationTemplateCodes.PolicyVersionPublishedCustomer,
                    Tokens: tokens,
                    Data: payloadData,
                    DeduplicationKeyPrefix: $"policy-cust-{policy.Id}"),
                scopeFacilityId: null,
                ct);
        }

        if (_notificationSettings.NotifyInternalStaffOnPolicyChange)
        {
            await notificationService.DispatchToRolesAsync(
                new NotificationDispatchRequest(
                    TemplateCode: NotificationTemplateCodes.PolicyVersionPublishedInternal,
                    Tokens: tokens,
                    Data: payloadData,
                    DeduplicationKeyPrefix: $"policy-int-{policy.Id}"),
                _notificationSettings.InternalPricingNotificationRoles,
                scopeFacilityId: null,
                ct);
        }
    }

    private static string ValidateAndNormalizeJsonObject(string? raw, Domain.Common.Error error)
    {
        if (string.IsNullOrWhiteSpace(raw))
            throw AppException.FromError(error);
        try
        {
            using var doc = JsonDocument.Parse(raw);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                throw AppException.FromError(error);
            return doc.RootElement.GetRawText();
        }
        catch (JsonException)
        {
            throw AppException.FromError(error);
        }
    }

    private static string Csv(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        var escaped = value.Replace("\"", "\"\"");
        return escaped.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{escaped}\"" : escaped;
    }

    private static OperationsPolicyDto MapPolicy(PolicyVersion p) => new()
    {
        Id = p.Id,
        PolicyType = p.PolicyType,
        Version = p.Version,
        Content = p.Content,
        ValidFrom = p.ValidFrom,
        ValidTo = p.ValidTo,
        CreatedBy = p.CreatedBy,
        CreatedAt = p.CreatedAt
    };

    private static OperationsPriceRangeDto MapPriceRange(PriceRange r) => new()
    {
        Id = r.Id,
        UnitTypeId = r.UnitTypeId,
        UnitTypeCode = r.UnitType?.Code ?? string.Empty,
        UnitTypeName = r.UnitType?.Name ?? string.Empty,
        MinMonthlyRate = r.MinMonthlyRate,
        MaxMonthlyRate = r.MaxMonthlyRate,
        ValidFrom = r.ValidFrom,
        ValidTo = r.ValidTo,
        CreatedBy = r.CreatedBy,
        CreatedAt = r.CreatedAt
    };
}
