using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Contracts.Common;
using ThreeKnightStorage.Contracts.Operations;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;

namespace ThreeKnightStorage.Infrastructure.Services;

public sealed partial class BusinessOperationsService
{
    public async Task<PagedResult<OperationsRateChangeRequestDto>> GetRateChangeRequestsAsync(
        OperationsRateChangeRequestQueryParameters query,
        long? scopedManagerUserId = null,
        CancellationToken ct = default)
    {
        query ??= new OperationsRateChangeRequestQueryParameters();

        var rows = db.FacilityRateChangeRequests
            .AsNoTracking()
            .Include(r => r.Facility)
            .Include(r => r.UnitType)
            .AsQueryable();

        if (scopedManagerUserId.HasValue)
        {
            var nowScope = DateTimeOffset.UtcNow;
            var assignedFacilityIds = await db.StaffFacilityAssignments
                .AsNoTracking()
                .Where(a => a.EmployeeId == scopedManagerUserId.Value
                         && a.StartsAt <= nowScope
                         && (a.EndsAt == null || a.EndsAt > nowScope))
                .Select(a => a.FacilityId)
                .Distinct()
                .ToListAsync(ct);

            if (assignedFacilityIds.Count == 0)
            {
                var emptyPageSize = query.PageSize < 1
                    ? OperationsConstants.DefaultPageSize
                    : Math.Min(query.PageSize, OperationsConstants.MaxPageSize);
                return new PagedResult<OperationsRateChangeRequestDto>(
                    Array.Empty<OperationsRateChangeRequestDto>(), 0, Math.Max(1, query.PageNumber), emptyPageSize);
            }
            rows = rows.Where(r => assignedFacilityIds.Contains(r.FacilityId));
        }

        if (query.FacilityId.HasValue)
            rows = rows.Where(r => r.FacilityId == query.FacilityId.Value);

        if (query.UnitTypeId.HasValue)
            rows = rows.Where(r => r.UnitTypeId == query.UnitTypeId.Value);

        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            var normalizedStatus = query.Status.Trim().ToLowerInvariant();
            if (!RateChangeRequestConstants.AllowedStatuses.Contains(normalizedStatus, StringComparer.OrdinalIgnoreCase))
                throw AppException.FromError(OperationsErrors.InvalidRateChangeStatusFilter);
            rows = rows.Where(r => r.Status == normalizedStatus);
        }

        var pageSize = query.PageSize < 1
            ? OperationsConstants.DefaultPageSize
            : Math.Min(query.PageSize, OperationsConstants.MaxPageSize);
        var pageNumber = Math.Clamp(query.PageNumber, 1, int.MaxValue / pageSize);

        var total = await rows.CountAsync(ct);
        var entities = await rows
            .OrderBy(r => r.Status == RateChangeRequestConstants.Pending ? 0 : 1)
            .ThenByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var userNames = await ResolveUserDisplayNamesAsync(
            entities.Select(e => e.RequestedBy)
                .Concat(entities.Where(e => e.ReviewedBy.HasValue).Select(e => e.ReviewedBy!.Value)),
            ct);

        var earliestSafeDates = await ComputeEarliestSafeValidFromByRequestIdAsync(entities, ct);

        var items = entities.Select(e =>
        {
            var dto = MapRateChangeRequest(e, userNames);
            if (earliestSafeDates.TryGetValue(e.Id, out var safeDate))
                dto.EarliestSafeValidFrom = safeDate;
            return dto;
        }).ToList();
        return new PagedResult<OperationsRateChangeRequestDto>(items, total, pageNumber, pageSize);
    }

    public async Task<OperationsRateChangeRequestDto> CreateRateChangeRequestAsync(
        CreateRateChangeRequestDto request,
        long actorUserId,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        Validate(request);
        await EnsureActorAsync(actorUserId, ct);

        var trimmedReason = request.Reason?.Trim() ?? string.Empty;
        var minReasonLen = Math.Max(1, _rateChangePolicySettings.MinReasonLength);
        var maxReasonLen = Math.Max(minReasonLen, _rateChangePolicySettings.MaxReasonLength);
        if (trimmedReason.Length < minReasonLen)
            throw AppException.FromError(OperationsErrors.RateChangeReasonTooShort(minReasonLen));
        if (trimmedReason.Length > maxReasonLen)
            throw AppException.FromError(OperationsErrors.RateChangeReasonTooLong(maxReasonLen));

        var facility = await GetFacilityAsync(request.FacilityId, ct);
        var unitType = await db.UnitTypes.FirstOrDefaultAsync(t => t.Id == request.UnitTypeId && t.IsActive, ct)
            ?? throw AppException.FromError(OperationsErrors.UnitTypeNotFound);

        if (!_rateChangePolicySettings.AllowMultiplePendingPerUnitType)
        {
            var hasPending = await db.FacilityRateChangeRequests.AnyAsync(
                r => r.FacilityId == facility.Id
                  && r.UnitTypeId == unitType.Id
                  && r.Status == RateChangeRequestConstants.Pending,
                ct);
            if (hasPending)
                throw AppException.FromError(OperationsErrors.PendingRateChangeRequestExists);
        }

        FacilityRate? targetRate;
        if (request.TargetRateId.HasValue)
        {
            targetRate = await db.FacilityRates.FirstOrDefaultAsync(
                r => r.Id == request.TargetRateId.Value
                  && r.FacilityId == facility.Id
                  && r.UnitTypeId == unitType.Id,
                ct) ?? throw AppException.FromError(OperationsErrors.RateNotFound);
        }
        else
        {
            targetRate = await db.FacilityRates
                .Where(r => r.FacilityId == facility.Id
                         && r.UnitTypeId == unitType.Id
                         && r.ValidFrom <= request.ValidFrom
                         && (r.ValidTo == null || r.ValidTo > request.ValidFrom))
                .OrderByDescending(r => r.ValidFrom)
                .ThenByDescending(r => r.Id)
                .FirstOrDefaultAsync(ct)
                ?? await db.FacilityRates
                    .Where(r => r.FacilityId == facility.Id && r.UnitTypeId == unitType.Id)
                    .OrderByDescending(r => r.ValidFrom)
                    .ThenByDescending(r => r.Id)
                    .FirstOrDefaultAsync(ct);
        }

        var proposedDeposit = request.ProposedDepositAmount ?? request.ProposedMonthlyRate;

        if (targetRate is not null
            && targetRate.MonthlyRate == request.ProposedMonthlyRate
            && targetRate.DepositAmount == proposedDeposit
            && targetRate.BookingFee == request.ProposedBookingFee
            && targetRate.ValidFrom == request.ValidFrom
            && targetRate.ValidTo == request.ValidTo)
        {
            throw AppException.FromError(OperationsErrors.RateChangeNoModification);
        }

        // Guard upfront against proposing a ValidFrom that conflicts with existing reservations on the active rate.
        var overlappingOpenRate = await db.FacilityRates
            .AsNoTracking()
            .FirstOrDefaultAsync(
                r => r.FacilityId == facility.Id
                  && r.UnitTypeId == unitType.Id
                  && ((r.ValidFrom == request.ValidFrom)
                      || (r.ValidFrom < request.ValidFrom && r.ValidTo == null)),
                ct);
        if (overlappingOpenRate is not null)
        {
            var blockingResDates = overlappingOpenRate.ValidFrom == request.ValidFrom
                ? await db.Reservations
                    .AsNoTracking()
                    .Where(r => r.FacilityRateId == overlappingOpenRate.Id)
                    .Select(r => r.StartDate)
                    .ToListAsync(ct)
                : await db.Reservations
                    .AsNoTracking()
                    .Where(r => r.FacilityRateId == overlappingOpenRate.Id && r.StartDate >= request.ValidFrom)
                    .Select(r => r.StartDate)
                    .ToListAsync(ct);

            if (blockingResDates.Count > 0)
            {
                var latestResStart = blockingResDates.Max();
                throw AppException.FromError(OperationsErrors.RateInUseUntilDate(latestResStart, latestResStart.AddDays(1)));
            }
        }

        var now = DateTimeOffset.UtcNow;
        var entity = new FacilityRateChangeRequest
        {
            FacilityId = facility.Id,
            Facility = facility,
            UnitTypeId = unitType.Id,
            UnitType = unitType,
            TargetRateId = targetRate?.Id,
            CurrentMonthlyRate = targetRate?.MonthlyRate,
            CurrentDepositAmount = targetRate?.DepositAmount,
            CurrentBookingFee = targetRate?.BookingFee,
            ProposedMonthlyRate = request.ProposedMonthlyRate,
            ProposedDepositAmount = proposedDeposit,
            ProposedBookingFee = request.ProposedBookingFee,
            ValidFrom = request.ValidFrom,
            ValidTo = request.ValidTo,
            Reason = trimmedReason,
            Status = RateChangeRequestConstants.Pending,
            RequestedBy = actorUserId,
            CreatedAt = now,
            UpdatedAt = now
        };

        db.FacilityRateChangeRequests.Add(entity);
        await SaveWithAuditAsync(
            actorUserId,
            nameof(FacilityRateChangeRequest),
            $"{facility.Id}:{unitType.Id}:{request.ValidFrom:yyyy-MM-dd}",
            null,
            MapRateChangeRequest(entity, new Dictionary<long, string>()),
            ct);

        var userNames = await ResolveUserDisplayNamesAsync([actorUserId], ct);
        var dto = MapRateChangeRequest(entity, userNames);
        await NotifyRateChangeRequestSubmittedAsync(entity, dto.RequestedByName, ct);
        return dto;
    }

    public async Task<OperationsRateChangeRequestDto> ApproveRateChangeRequestAsync(
        long requestId,
        ApproveRateChangeRequestDto? request,
        long actorUserId,
        CancellationToken ct = default)
    {
        await EnsureActorAsync(actorUserId, ct);

        var reviewNote = request?.ReviewNote?.Trim();
        var maxNoteLen = Math.Max(1, _rateChangePolicySettings.MaxReviewNoteLength);
        if (!string.IsNullOrEmpty(reviewNote) && reviewNote.Length > maxNoteLen)
            throw AppException.FromError(OperationsErrors.RateChangeReviewNoteTooLong(maxNoteLen));

        var entity = await db.FacilityRateChangeRequests
            .Include(r => r.Facility)
            .Include(r => r.UnitType)
            .Include(r => r.TargetRate)
            .FirstOrDefaultAsync(r => r.Id == requestId, ct)
            ?? throw AppException.FromError(OperationsErrors.RateChangeRequestNotFound);

        if (!entity.IsPending)
            throw AppException.FromError(OperationsErrors.RateChangeRequestNotPending);

        var effectiveValidFrom = request?.EffectiveValidFrom ?? entity.ValidFrom;
        var effectiveValidTo = request?.EffectiveValidTo ?? entity.ValidTo;
        if (effectiveValidTo.HasValue && effectiveValidTo.Value <= effectiveValidFrom)
            throw AppException.FromError(OperationsErrors.InvalidDates);

        var oldSnapshot = JsonSerializer.Serialize(MapRateChangeRequest(entity, new Dictionary<long, string>()));

        IDbContextTransaction? transaction = null;
        if (db.Database.IsSqlServer() && db.Database.CurrentTransaction is null)
        {
            transaction = await db.Database.BeginTransactionAsync(ct);
        }

        try
        {
            // Update the existing rate row in place only when targeting the exact same start date;
            // otherwise create a new effective period (auto-closing any open-ended prior rate).
            long? targetRateIdForUpsert = entity.TargetRate is not null && entity.TargetRate.ValidFrom == effectiveValidFrom
                ? entity.TargetRate.Id
                : null;

            var appliedRate = await UpsertRateAsync(
                new OperationsUpsertRateRequest
                {
                    Id = targetRateIdForUpsert,
                    FacilityId = entity.FacilityId,
                    UnitTypeId = entity.UnitTypeId,
                    MonthlyRate = entity.ProposedMonthlyRate,
                    DepositAmount = entity.ProposedDepositAmount,
                    BookingFee = entity.ProposedBookingFee,
                    ValidFrom = effectiveValidFrom,
                    ValidTo = effectiveValidTo
                },
                actorUserId,
                ct);

            entity.ValidFrom = effectiveValidFrom;
            entity.ValidTo = effectiveValidTo;

            var now = DateTimeOffset.UtcNow;
            entity.Approve(actorUserId, appliedRate.Id, reviewNote, now);

            db.AuditLogs.Add(new AuditLog
            {
                ActorUserId = actorUserId,
                ActorRole = RoleConstants.BusinessOperationsManager,
                EntitySchema = AdminConstants.DefaultAuditSchema,
                EntityType = nameof(FacilityRateChangeRequest),
                EntityId = entity.Id.ToString(CultureInfo.InvariantCulture),
                Action = RateChangeRequestConstants.AuditActionApprove,
                OldValues = oldSnapshot,
                NewValues = JsonSerializer.Serialize(MapRateChangeRequest(entity, new Dictionary<long, string>())),
                OccurredAt = now
            });

            await db.SaveChangesAsync(ct);

            if (transaction is not null)
                await transaction.CommitAsync(ct);
        }
        catch
        {
            if (transaction is not null)
                await transaction.RollbackAsync(ct);
            throw;
        }
        finally
        {
            if (transaction is not null)
                await transaction.DisposeAsync();
        }

        var userNames = await ResolveUserDisplayNamesAsync([entity.RequestedBy, actorUserId], ct);
        await NotifyRateChangeRequestApprovedAsync(entity, ct);
        return MapRateChangeRequest(entity, userNames);
    }

    public async Task<OperationsRateChangeRequestDto> RejectRateChangeRequestAsync(
        long requestId,
        RejectRateChangeRequestDto request,
        long actorUserId,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        await EnsureActorAsync(actorUserId, ct);

        var reviewNote = request.ReviewNote?.Trim() ?? string.Empty;
        var minNoteLen = Math.Max(1, _rateChangePolicySettings.MinReviewNoteLength);
        var maxNoteLen = Math.Max(minNoteLen, _rateChangePolicySettings.MaxReviewNoteLength);
        if (reviewNote.Length < minNoteLen)
            throw AppException.FromError(OperationsErrors.RateChangeReviewNoteRequired(minNoteLen));
        if (reviewNote.Length > maxNoteLen)
            throw AppException.FromError(OperationsErrors.RateChangeReviewNoteTooLong(maxNoteLen));

        var entity = await db.FacilityRateChangeRequests
            .Include(r => r.Facility)
            .Include(r => r.UnitType)
            .FirstOrDefaultAsync(r => r.Id == requestId, ct)
            ?? throw AppException.FromError(OperationsErrors.RateChangeRequestNotFound);

        var oldSnapshot = JsonSerializer.Serialize(MapRateChangeRequest(entity, new Dictionary<long, string>()));
        var now = DateTimeOffset.UtcNow;
        entity.Reject(actorUserId, reviewNote, now);

        db.AuditLogs.Add(new AuditLog
        {
            ActorUserId = actorUserId,
            ActorRole = RoleConstants.BusinessOperationsManager,
            EntitySchema = AdminConstants.DefaultAuditSchema,
            EntityType = nameof(FacilityRateChangeRequest),
            EntityId = entity.Id.ToString(CultureInfo.InvariantCulture),
            Action = RateChangeRequestConstants.AuditActionReject,
            OldValues = oldSnapshot,
            NewValues = JsonSerializer.Serialize(MapRateChangeRequest(entity, new Dictionary<long, string>())),
            OccurredAt = now
        });

        await db.SaveChangesAsync(ct);

        var userNames = await ResolveUserDisplayNamesAsync([entity.RequestedBy, actorUserId], ct);
        await NotifyRateChangeRequestRejectedAsync(entity, ct);
        return MapRateChangeRequest(entity, userNames);
    }

    public async Task<OperationsRateChangeRequestDto> CancelRateChangeRequestAsync(
        long requestId,
        CancelRateChangeRequestDto? request,
        long actorUserId,
        bool isBusinessOperationsManager,
        CancellationToken ct = default)
    {
        await EnsureActorAsync(actorUserId, ct);

        var cancelNote = request?.Note?.Trim();
        var maxNoteLen = Math.Max(1, _rateChangePolicySettings.MaxReviewNoteLength);
        if (!string.IsNullOrEmpty(cancelNote) && cancelNote.Length > maxNoteLen)
            throw AppException.FromError(OperationsErrors.RateChangeReviewNoteTooLong(maxNoteLen));

        var entity = await db.FacilityRateChangeRequests
            .Include(r => r.Facility)
            .Include(r => r.UnitType)
            .FirstOrDefaultAsync(r => r.Id == requestId, ct)
            ?? throw AppException.FromError(OperationsErrors.RateChangeRequestNotFound);

        if (!isBusinessOperationsManager)
        {
            var nowCheck = DateTimeOffset.UtcNow;
            var hasAccess = await db.StaffFacilityAssignments.AnyAsync(
                a => a.EmployeeId == actorUserId
                  && a.FacilityId == entity.FacilityId
                  && a.StartsAt <= nowCheck
                  && (a.EndsAt == null || a.EndsAt > nowCheck),
                ct);
            if (!hasAccess)
                throw AppException.FromError(ManagerErrors.NotAssignedToFacility);
        }

        var oldSnapshot = JsonSerializer.Serialize(MapRateChangeRequest(entity, new Dictionary<long, string>()));
        var now = DateTimeOffset.UtcNow;
        entity.Cancel(now, cancelNote);

        db.AuditLogs.Add(new AuditLog
        {
            ActorUserId = actorUserId,
            ActorRole = isBusinessOperationsManager ? RoleConstants.BusinessOperationsManager : RoleConstants.FacilityManager,
            EntitySchema = AdminConstants.DefaultAuditSchema,
            EntityType = nameof(FacilityRateChangeRequest),
            EntityId = entity.Id.ToString(CultureInfo.InvariantCulture),
            Action = RateChangeRequestConstants.AuditActionCancel,
            OldValues = oldSnapshot,
            NewValues = JsonSerializer.Serialize(MapRateChangeRequest(entity, new Dictionary<long, string>())),
            OccurredAt = now
        });

        await db.SaveChangesAsync(ct);

        var ids = new List<long> { entity.RequestedBy };
        if (entity.ReviewedBy.HasValue) ids.Add(entity.ReviewedBy.Value);
        var userNames = await ResolveUserDisplayNamesAsync(ids, ct);
        return MapRateChangeRequest(entity, userNames);
    }

    private async Task<Dictionary<long, DateOnly>> ComputeEarliestSafeValidFromByRequestIdAsync(
        IReadOnlyList<FacilityRateChangeRequest> entities,
        CancellationToken ct)
    {
        var pending = entities.Where(e => e.IsPending).ToList();
        var result = new Dictionary<long, DateOnly>();
        if (pending.Count == 0)
            return result;

        var facilityIds = pending.Select(e => e.FacilityId).Distinct().ToList();
        var unitTypeIds = pending.Select(e => e.UnitTypeId).Distinct().ToList();

        var activeRates = await db.FacilityRates
            .AsNoTracking()
            .Where(r => facilityIds.Contains(r.FacilityId) && unitTypeIds.Contains(r.UnitTypeId))
            .Select(r => new { r.Id, r.FacilityId, r.UnitTypeId, r.ValidFrom, r.ValidTo })
            .ToListAsync(ct);

        if (activeRates.Count == 0)
            return result;

        var rateIds = activeRates.Select(r => r.Id).ToList();
        var maxStartByRateId = await db.Reservations
            .AsNoTracking()
            .Where(r => rateIds.Contains(r.FacilityRateId))
            .GroupBy(r => r.FacilityRateId)
            .Select(g => new { FacilityRateId = g.Key, MaxStartDate = g.Max(x => x.StartDate) })
            .ToDictionaryAsync(x => x.FacilityRateId, x => x.MaxStartDate, ct);

        foreach (var req in pending)
        {
            var matchingRates = activeRates.Where(r =>
                r.FacilityId == req.FacilityId
                && r.UnitTypeId == req.UnitTypeId
                && (r.ValidFrom == req.ValidFrom || (r.ValidFrom < req.ValidFrom && r.ValidTo == null)));

            DateOnly? latestBlocking = null;
            foreach (var rate in matchingRates)
            {
                if (!maxStartByRateId.TryGetValue(rate.Id, out var maxStart))
                    continue;
                var blocks = rate.ValidFrom == req.ValidFrom || maxStart >= req.ValidFrom;
                if (blocks && (!latestBlocking.HasValue || maxStart > latestBlocking.Value))
                    latestBlocking = maxStart;
            }

            if (latestBlocking.HasValue)
                result[req.Id] = latestBlocking.Value.AddDays(1);
        }

        return result;
    }

    private async Task<Dictionary<long, string>> ResolveUserDisplayNamesAsync(
        IEnumerable<long> userIds,
        CancellationToken ct)
    {
        var distinctIds = userIds.Distinct().ToList();
        if (distinctIds.Count == 0)
            return new Dictionary<long, string>();

        var employees = await db.EmployeeProfiles
            .AsNoTracking()
            .Where(e => distinctIds.Contains(e.UserId))
            .Select(e => new { e.UserId, e.FullName })
            .ToDictionaryAsync(e => e.UserId, e => e.FullName, ct);

        var missingIds = distinctIds.Where(id => !employees.ContainsKey(id)).ToList();
        if (missingIds.Count > 0)
        {
            var emails = await db.Users
                .AsNoTracking()
                .Where(u => missingIds.Contains(u.Id))
                .Select(u => new { u.Id, u.Email })
                .ToDictionaryAsync(u => u.Id, u => u.Email, ct);

            foreach (var kv in emails)
                employees[kv.Key] = kv.Value;
        }

        return employees;
    }

    private static OperationsRateChangeRequestDto MapRateChangeRequest(
        FacilityRateChangeRequest entity,
        IReadOnlyDictionary<long, string> userNames)
    {
        decimal? delta = entity.CurrentMonthlyRate.HasValue
            ? entity.ProposedMonthlyRate - entity.CurrentMonthlyRate.Value
            : null;
        decimal? deltaPercent = entity.CurrentMonthlyRate is > 0m
            ? Math.Round((entity.ProposedMonthlyRate - entity.CurrentMonthlyRate.Value) * 100m / entity.CurrentMonthlyRate.Value, 2)
            : null;

        userNames.TryGetValue(entity.RequestedBy, out var requesterName);
        string? reviewerName = null;
        if (entity.ReviewedBy.HasValue && userNames.TryGetValue(entity.ReviewedBy.Value, out var foundReviewer))
            reviewerName = foundReviewer;

        return new OperationsRateChangeRequestDto
        {
            Id = entity.Id,
            FacilityId = entity.FacilityId,
            FacilityCode = entity.Facility?.Code ?? string.Empty,
            FacilityName = entity.Facility?.Name ?? string.Empty,
            UnitTypeId = entity.UnitTypeId,
            UnitTypeCode = entity.UnitType?.Code ?? string.Empty,
            UnitTypeName = entity.UnitType?.Name ?? string.Empty,
            TargetRateId = entity.TargetRateId,
            CurrentMonthlyRate = entity.CurrentMonthlyRate,
            CurrentDepositAmount = entity.CurrentDepositAmount,
            CurrentBookingFee = entity.CurrentBookingFee,
            ProposedMonthlyRate = entity.ProposedMonthlyRate,
            ProposedDepositAmount = entity.ProposedDepositAmount,
            ProposedBookingFee = entity.ProposedBookingFee,
            MonthlyRateDelta = delta,
            MonthlyRateDeltaPercent = deltaPercent,
            ValidFrom = entity.ValidFrom,
            ValidTo = entity.ValidTo,
            Reason = entity.Reason,
            Status = entity.Status,
            RequestedBy = entity.RequestedBy,
            RequestedByName = requesterName ?? $"User #{entity.RequestedBy}",
            ReviewedBy = entity.ReviewedBy,
            ReviewedByName = reviewerName,
            ReviewedAt = entity.ReviewedAt,
            ReviewNote = entity.ReviewNote,
            AppliedRateId = entity.AppliedRateId,
            CreatedAt = entity.CreatedAt,
            UpdatedAt = entity.UpdatedAt
        };
    }

    private async Task NotifyRateChangeRequestSubmittedAsync(
        FacilityRateChangeRequest entity,
        string requesterName,
        CancellationToken ct)
    {
        if (notificationService is null)
            return;

        var culture = ResolveNotificationCulture();
        var effectiveFrom = entity.ValidFrom.ToString(_notificationSettings.DateFormat, culture);
        var effectiveToClause = entity.ValidTo.HasValue
            ? $" đến {entity.ValidTo.Value.ToString(_notificationSettings.DateFormat, culture)}"
            : string.Empty;

        await notificationService.DispatchToRolesAsync(
            new NotificationDispatchRequest(
                TemplateCode: NotificationTemplateCodes.RateChangeRequestSubmitted,
                Tokens: new Dictionary<string, string?>
                {
                    ["RequestId"] = entity.Id.ToString(CultureInfo.InvariantCulture),
                    ["RequesterName"] = requesterName,
                    ["FacilityName"] = entity.Facility?.Name ?? $"#{entity.FacilityId}",
                    ["UnitTypeName"] = entity.UnitType?.Name ?? $"#{entity.UnitTypeId}",
                    ["CurrentMonthlyRate"] = entity.CurrentMonthlyRate.HasValue
                        ? FormatMoney(entity.CurrentMonthlyRate.Value, culture)
                        : "Chưa thiết lập",
                    ["ProposedMonthlyRate"] = FormatMoney(entity.ProposedMonthlyRate, culture),
                    ["EffectiveFrom"] = effectiveFrom,
                    ["EffectiveToClause"] = effectiveToClause,
                    ["Reason"] = entity.Reason
                },
                Data: new
                {
                    requestId = entity.Id,
                    facilityId = entity.FacilityId,
                    unitTypeId = entity.UnitTypeId,
                    proposedMonthlyRate = entity.ProposedMonthlyRate,
                    validFrom = entity.ValidFrom,
                    validTo = entity.ValidTo,
                    status = entity.Status
                },
                DeduplicationKeyPrefix: $"rate-chg-sub-{entity.Id}"),
            [RoleConstants.BusinessOperationsManager],
            scopeFacilityId: null,
            ct);
    }

    private async Task NotifyRateChangeRequestApprovedAsync(
        FacilityRateChangeRequest entity,
        CancellationToken ct)
    {
        if (notificationService is null)
            return;

        var culture = ResolveNotificationCulture();
        var effectiveFrom = entity.ValidFrom.ToString(_notificationSettings.DateFormat, culture);
        var effectiveToClause = entity.ValidTo.HasValue
            ? $" đến {entity.ValidTo.Value.ToString(_notificationSettings.DateFormat, culture)}"
            : string.Empty;
        var reviewNoteClause = string.IsNullOrWhiteSpace(entity.ReviewNote)
            ? string.Empty
            : $" Ghi chú duyệt: {entity.ReviewNote}";

        await notificationService.DispatchToUsersAsync(
            new NotificationDispatchRequest(
                TemplateCode: NotificationTemplateCodes.RateChangeRequestApproved,
                Tokens: new Dictionary<string, string?>
                {
                    ["RequestId"] = entity.Id.ToString(CultureInfo.InvariantCulture),
                    ["FacilityName"] = entity.Facility?.Name ?? $"#{entity.FacilityId}",
                    ["UnitTypeName"] = entity.UnitType?.Name ?? $"#{entity.UnitTypeId}",
                    ["ProposedMonthlyRate"] = FormatMoney(entity.ProposedMonthlyRate, culture),
                    ["EffectiveFrom"] = effectiveFrom,
                    ["EffectiveToClause"] = effectiveToClause,
                    ["ReviewNoteClause"] = reviewNoteClause
                },
                Data: new
                {
                    requestId = entity.Id,
                    facilityId = entity.FacilityId,
                    unitTypeId = entity.UnitTypeId,
                    appliedRateId = entity.AppliedRateId,
                    status = entity.Status
                },
                DeduplicationKeyPrefix: $"rate-chg-app-{entity.Id}"),
            [entity.RequestedBy],
            ct);
    }

    private async Task NotifyRateChangeRequestRejectedAsync(
        FacilityRateChangeRequest entity,
        CancellationToken ct)
    {
        if (notificationService is null)
            return;

        var culture = ResolveNotificationCulture();
        await notificationService.DispatchToUsersAsync(
            new NotificationDispatchRequest(
                TemplateCode: NotificationTemplateCodes.RateChangeRequestRejected,
                Tokens: new Dictionary<string, string?>
                {
                    ["RequestId"] = entity.Id.ToString(CultureInfo.InvariantCulture),
                    ["FacilityName"] = entity.Facility?.Name ?? $"#{entity.FacilityId}",
                    ["UnitTypeName"] = entity.UnitType?.Name ?? $"#{entity.UnitTypeId}",
                    ["ProposedMonthlyRate"] = FormatMoney(entity.ProposedMonthlyRate, culture),
                    ["ReviewNote"] = entity.ReviewNote ?? string.Empty
                },
                Data: new
                {
                    requestId = entity.Id,
                    facilityId = entity.FacilityId,
                    unitTypeId = entity.UnitTypeId,
                    status = entity.Status
                },
                DeduplicationKeyPrefix: $"rate-chg-rej-{entity.Id}"),
            [entity.RequestedBy],
            ct);
    }
}
