using Microsoft.EntityFrameworkCore;
using ThreeKnightStorage.Contracts.Operations;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Common;

namespace ThreeKnightStorage.Infrastructure.Services;

public partial class FacilityManagerService
{
    public async Task<PeakAccessHoursResponseDto> GetPeakAccessHoursAsync(
        PeakAccessHoursQueryParameters query,
        long currentUserId,
        bool isGlobalOperations,
        CancellationToken cancellationToken = default)
    {
        query ??= new PeakAccessHoursQueryParameters();
        var now = DateTimeOffset.UtcNow;

        var defaultLookbackDays = Math.Max(1, _analyticsSettings.DefaultLookbackDays);
        var maxLookbackDays = Math.Max(defaultLookbackDays, _analyticsSettings.MaxLookbackDays);

        var effectiveTo = query.To?.ToUniversalTime() ?? now;
        var effectiveFrom = query.From?.ToUniversalTime() ?? effectiveTo.AddDays(-defaultLookbackDays);

        if (effectiveFrom >= effectiveTo)
            throw AppException.FromError(OperationsErrors.InvalidDates);

        if ((effectiveTo - effectiveFrom).TotalDays > maxLookbackDays)
            throw AppException.FromError(OperationsErrors.DateRangeTooLargeFor(maxLookbackDays));

        var normalizedFilter = NormalizeAccessEventResultFilter(query.Result);

        // 1. Resolve authorized facility scope strictly from role + active StaffFacilityAssignments.
        List<(long Id, string Name, string? Timezone)> scopedFacilities;
        if (query.FacilityId.HasValue)
        {
            await EnsureFacilityAccessAsync(query.FacilityId.Value, currentUserId, isGlobalOperations, cancellationToken);
            var single = await _dbContext.Facilities
                .AsNoTracking()
                .Where(f => f.Id == query.FacilityId.Value)
                .Select(f => new { f.Id, f.Name, f.Timezone })
                .FirstAsync(cancellationToken);
            scopedFacilities = [(single.Id, single.Name, single.Timezone)];
        }
        else if (isGlobalOperations)
        {
            scopedFacilities = (await _dbContext.Facilities
                .AsNoTracking()
                .OrderBy(f => f.Id)
                .Select(f => new { f.Id, f.Name, f.Timezone })
                .ToListAsync(cancellationToken))
                .Select(f => (f.Id, f.Name, (string?)f.Timezone))
                .ToList();
        }
        else
        {
            var assignedIds = await _dbContext.StaffFacilityAssignments
                .AsNoTracking()
                .Where(sfa => sfa.EmployeeId == currentUserId && (sfa.EndsAt == null || sfa.EndsAt > now))
                .Select(sfa => sfa.FacilityId)
                .Distinct()
                .ToListAsync(cancellationToken);

            if (assignedIds.Count == 0)
                throw AppException.FromError(ManagerErrors.NotAssignedToFacility);

            scopedFacilities = (await _dbContext.Facilities
                .AsNoTracking()
                .Where(f => assignedIds.Contains(f.Id))
                .OrderBy(f => f.Id)
                .Select(f => new { f.Id, f.Name, f.Timezone })
                .ToListAsync(cancellationToken))
                .Select(f => (f.Id, f.Name, (string?)f.Timezone))
                .ToList();
        }

        var scopedIds = scopedFacilities.Select(f => f.Id).ToList();
        var facilityTimeZones = scopedFacilities.ToDictionary(
            f => f.Id,
            f => TimeZoneHelper.ResolveTimeZone(f.Timezone, RentalDefaults.DefaultTimezone));

        var slotCount = PeakAccessAnalyticsConstants.SlotCount;
        var slotHours = PeakAccessAnalyticsConstants.SlotDurationHours;

        var grantedCounts = new int[slotCount];
        var deniedCounts = new int[slotCount];
        var errorCounts = new int[slotCount];
        var checkInCounts = new int[slotCount];
        var checkOutCounts = new int[slotCount];
        var slotShiftIds = Enumerable.Range(0, slotCount).Select(_ => new HashSet<long>()).ToArray();
        var slotEmployeeIds = Enumerable.Range(0, slotCount).Select(_ => new HashSet<long>()).ToArray();
        var slotAssignments = Enumerable.Range(0, slotCount).Select(_ => new HashSet<(long ShiftId, long EmployeeId)>()).ToArray();
        var slotAttended = Enumerable.Range(0, slotCount).Select(_ => new HashSet<(long ShiftId, long EmployeeId)>()).ToArray();

        if (scopedIds.Count > 0)
        {
            // 2. Load raw access events in [effectiveFrom, effectiveTo] and bucket strictly by Facility.Timezone (never raw UTC).
            var events = await _dbContext.AccessEvents
                .AsNoTracking()
                .Where(ae => scopedIds.Contains(ae.AccessPoint.FacilityId)
                          && ae.OccurredAt >= effectiveFrom
                          && ae.OccurredAt <= effectiveTo)
                .Select(ae => new
                {
                    ae.AccessPoint.FacilityId,
                    ae.OccurredAt,
                    ae.Result
                })
                .ToListAsync(cancellationToken);

            foreach (var ev in events)
            {
                var res = ev.Result?.Trim().ToLowerInvariant() ?? string.Empty;
                if (!MatchesAccessResultFilter(res, normalizedFilter))
                    continue;

                if (!facilityTimeZones.TryGetValue(ev.FacilityId, out var tz))
                    continue;

                var slotIndex = GetLocalSlotIndex(ev.OccurredAt, tz, slotHours, slotCount);

                switch (res)
                {
                    case PeakAccessAnalyticsConstants.ResultGranted:
                        grantedCounts[slotIndex]++;
                        break;
                    case PeakAccessAnalyticsConstants.ResultDenied:
                        deniedCounts[slotIndex]++;
                        break;
                    case PeakAccessAnalyticsConstants.ResultError:
                        errorCounts[slotIndex]++;
                        break;
                }
            }

            // 3. Load counter check-ins (RentalAgreements.CheckedInAt) and check-outs (completed check_out/move_out inspections,
            //    plus legacy CheckedOutAt fallback only when no completed checkout inspection exists for that agreement).
            //    Intentionally unaffected by the access_events `result` filter.
            var checkIns = await _dbContext.RentalAgreements
                .AsNoTracking()
                .Where(ra => scopedIds.Contains(ra.FacilityId)
                          && ra.CheckedInAt.HasValue
                          && ra.CheckedInAt.Value >= effectiveFrom
                          && ra.CheckedInAt.Value <= effectiveTo)
                .Select(ra => new { ra.FacilityId, OccurredAt = ra.CheckedInAt!.Value })
                .ToListAsync(cancellationToken);

            foreach (var ci in checkIns)
            {
                if (!facilityTimeZones.TryGetValue(ci.FacilityId, out var tz))
                    continue;

                checkInCounts[GetLocalSlotIndex(ci.OccurredAt, tz, slotHours, slotCount)]++;
            }

            var checkOutInspections = await _dbContext.Inspections
                .AsNoTracking()
                .Where(i => scopedIds.Contains(i.FacilityId)
                         && i.Status == InspectionStatusConstants.Completed
                         && (i.InspectionType == InspectionTypeConstants.CheckOut
                             || i.InspectionType == PeakAccessAnalyticsConstants.LegacyMoveOutInspectionType))
                .Select(i => new
                {
                    i.FacilityId,
                    OccurredAt = i.InspectedAt ?? i.CreatedAt
                })
                .Where(i => i.OccurredAt >= effectiveFrom && i.OccurredAt <= effectiveTo)
                .ToListAsync(cancellationToken);

            foreach (var co in checkOutInspections)
            {
                if (!facilityTimeZones.TryGetValue(co.FacilityId, out var tz))
                    continue;

                checkOutCounts[GetLocalSlotIndex(co.OccurredAt, tz, slotHours, slotCount)]++;
            }

            var checkOutFallbackAgreements = await _dbContext.RentalAgreements
                .AsNoTracking()
                .Where(ra => scopedIds.Contains(ra.FacilityId)
                          && ra.CheckedOutAt.HasValue
                          && ra.CheckedOutAt.Value >= effectiveFrom
                          && ra.CheckedOutAt.Value <= effectiveTo
                          && !_dbContext.Inspections.Any(i =>
                              i.AgreementId == ra.Id
                              && i.Status == InspectionStatusConstants.Completed
                              && (i.InspectionType == InspectionTypeConstants.CheckOut
                                  || i.InspectionType == PeakAccessAnalyticsConstants.LegacyMoveOutInspectionType)))
                .Select(ra => new { ra.FacilityId, OccurredAt = ra.CheckedOutAt!.Value })
                .ToListAsync(cancellationToken);

            foreach (var co in checkOutFallbackAgreements)
            {
                if (!facilityTimeZones.TryGetValue(co.FacilityId, out var tz))
                    continue;

                checkOutCounts[GetLocalSlotIndex(co.OccurredAt, tz, slotHours, slotCount)]++;
            }

            // 4. Compute exact shift & non-absent assignment intersections per local 4-hour slot (handles overnight shifts & DST).
            var shifts = await _dbContext.StaffShifts
                .AsNoTracking()
                .Include(s => s.ShiftAssignments)
                .Where(s => scopedIds.Contains(s.FacilityId)
                         && s.Status != StaffShiftStatusConstants.Cancelled
                         && s.StartsAt < effectiveTo
                         && s.EndsAt > effectiveFrom)
                .ToListAsync(cancellationToken);

            foreach (var shift in shifts)
            {
                if (!facilityTimeZones.TryGetValue(shift.FacilityId, out var tz))
                    continue;

                var clippedStart = shift.StartsAt > effectiveFrom ? shift.StartsAt.ToUniversalTime() : effectiveFrom;
                var clippedEnd = shift.EndsAt < effectiveTo ? shift.EndsAt.ToUniversalTime() : effectiveTo;
                if (clippedEnd <= clippedStart)
                    continue;

                var activeAssignments = shift.ShiftAssignments
                    .Where(sa => !string.Equals(sa.Status, ShiftAssignmentStatusConstants.Absent, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                var localStartDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clippedStart, tz).DateTime);
                var localEndDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clippedEnd, tz).DateTime);

                for (var day = localStartDate; day <= localEndDate; day = day.AddDays(1))
                {
                    for (var slotIndex = 0; slotIndex < slotCount; slotIndex++)
                    {
                        var startHour = slotIndex * slotHours;
                        var endHour = startHour + slotHours;

                        var slotStartLocal = day.ToDateTime(new TimeOnly(startHour, 0));
                        var slotEndLocal = endHour == 24
                            ? day.AddDays(1).ToDateTime(TimeOnly.MinValue)
                            : day.ToDateTime(new TimeOnly(endHour, 0));

                        var slotStartUtc = TimeZoneHelper.LocalToUtcSafe(slotStartLocal, tz, preferLaterOnAmbiguous: false);
                        var slotEndUtc = TimeZoneHelper.LocalToUtcSafe(slotEndLocal, tz, preferLaterOnAmbiguous: true);

                        if (clippedStart < slotEndUtc && clippedEnd > slotStartUtc)
                        {
                            slotShiftIds[slotIndex].Add(shift.Id);
                            foreach (var sa in activeAssignments)
                            {
                                slotEmployeeIds[slotIndex].Add(sa.EmployeeId);
                                slotAssignments[slotIndex].Add((shift.Id, sa.EmployeeId));
                                if (sa.CheckInAt.HasValue)
                                {
                                    slotAttended[slotIndex].Add((shift.Id, sa.EmployeeId));
                                }
                            }
                        }
                    }
                }
            }
        }

        var slots = new List<PeakAccessSlotDto>(slotCount);
        for (var i = 0; i < slotCount; i++)
        {
            var startHour = i * slotHours;
            var endHour = startHour + slotHours;
            var total = grantedCounts[i] + deniedCounts[i] + errorCounts[i];

            slots.Add(new PeakAccessSlotDto(
                SlotIndex: i,
                Label: $"{startHour:D2}:00-{endHour:D2}:00",
                StartHour: startHour,
                EndHour: endHour,
                GrantedCount: grantedCounts[i],
                DeniedCount: deniedCounts[i],
                ErrorCount: errorCounts[i],
                TotalEvents: total,
                CheckInCount: checkInCounts[i],
                CheckOutCount: checkOutCounts[i],
                ShiftCount: slotShiftIds[i].Count,
                AssignedStaffCount: slotEmployeeIds[i].Count,
                ShiftAssignmentCount: slotAssignments[i].Count,
                AttendedAssignmentCount: slotAttended[i].Count));
        }

        var totalGranted = grantedCounts.Sum();
        var totalDenied = deniedCounts.Sum();
        var totalError = errorCounts.Sum();
        var totalEvents = totalGranted + totalDenied + totalError;
        var totalCheckIns = checkInCounts.Sum();
        var totalCheckOuts = checkOutCounts.Sum();

        var peakSlot = totalEvents > 0
            ? slots.OrderByDescending(s => s.TotalEvents).ThenBy(s => s.SlotIndex).First()
            : null;
        var peakCheckInSlot = totalCheckIns > 0
            ? slots.OrderByDescending(s => s.CheckInCount).ThenBy(s => s.SlotIndex).First()
            : null;
        var peakCheckOutSlot = totalCheckOuts > 0
            ? slots.OrderByDescending(s => s.CheckOutCount).ThenBy(s => s.SlotIndex).First()
            : null;

        string? resolvedFacilityName = scopedFacilities.Count == 1 && query.FacilityId.HasValue
            ? scopedFacilities[0].Name
            : null;

        var effectiveTimezone = scopedFacilities.Count == 1
            ? facilityTimeZones[scopedFacilities[0].Id].Id
            : PeakAccessAnalyticsConstants.MultiFacilityTimezoneLabel;

        return new PeakAccessHoursResponseDto(
            FacilityId: query.FacilityId,
            FacilityName: resolvedFacilityName,
            EffectiveTimezone: effectiveTimezone,
            ScopedFacilityIds: scopedIds,
            From: effectiveFrom,
            To: effectiveTo,
            ResultFilter: normalizedFilter,
            SlotDurationHours: slotHours,
            TotalGrantedCount: totalGranted,
            TotalDeniedCount: totalDenied,
            TotalErrorCount: totalError,
            TotalEvents: totalEvents,
            TotalCheckInCount: totalCheckIns,
            TotalCheckOutCount: totalCheckOuts,
            PeakSlot: peakSlot,
            PeakCheckInSlot: peakCheckInSlot,
            PeakCheckOutSlot: peakCheckOutSlot,
            Slots: slots);
    }

    private static int GetLocalSlotIndex(DateTimeOffset occurredAt, TimeZoneInfo tz, int slotHours, int slotCount)
    {
        var localDateTime = TimeZoneInfo.ConvertTime(occurredAt, tz).DateTime;
        return Math.Clamp(localDateTime.Hour / slotHours, 0, slotCount - 1);
    }

    private static string NormalizeAccessEventResultFilter(string? rawResult)
    {
        if (string.IsNullOrWhiteSpace(rawResult))
            return PeakAccessAnalyticsConstants.ResultFilterGrantedAndDenied;

        var normalized = rawResult.Trim().ToLowerInvariant();
        return normalized switch
        {
            PeakAccessAnalyticsConstants.ResultFilterGrantedAndDenied => PeakAccessAnalyticsConstants.ResultFilterGrantedAndDenied,
            PeakAccessAnalyticsConstants.ResultFilterAllAlias => PeakAccessAnalyticsConstants.ResultFilterGrantedAndDenied,
            PeakAccessAnalyticsConstants.ResultGranted => PeakAccessAnalyticsConstants.ResultGranted,
            PeakAccessAnalyticsConstants.ResultDenied => PeakAccessAnalyticsConstants.ResultDenied,
            PeakAccessAnalyticsConstants.ResultError => PeakAccessAnalyticsConstants.ResultError,
            _ => throw AppException.FromError(OperationsErrors.InvalidAccessEventResultFilter)
        };
    }

    private static bool MatchesAccessResultFilter(string eventResult, string normalizedFilter) =>
        normalizedFilter switch
        {
            PeakAccessAnalyticsConstants.ResultFilterGrantedAndDenied =>
                eventResult is PeakAccessAnalyticsConstants.ResultGranted or PeakAccessAnalyticsConstants.ResultDenied,
            PeakAccessAnalyticsConstants.ResultGranted => eventResult == PeakAccessAnalyticsConstants.ResultGranted,
            PeakAccessAnalyticsConstants.ResultDenied => eventResult == PeakAccessAnalyticsConstants.ResultDenied,
            PeakAccessAnalyticsConstants.ResultError => eventResult == PeakAccessAnalyticsConstants.ResultError,
            _ => false
        };
}
