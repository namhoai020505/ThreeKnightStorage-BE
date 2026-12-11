using Microsoft.EntityFrameworkCore;
using ThreeKnightStorage.Contracts.Customer.Facilities;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Persistence;

namespace ThreeKnightStorage.Infrastructure.Common;

internal static class FacilityShiftCoverageQuery
{
    public static async Task<FacilityShiftCoverageDto> EvaluateAsync(
        ThreeKnightStorageDbContext db,
        long facilityId,
        DateOnly? requestedDate,
        DateTimeOffset now,
        string? defaultTimezone,
        CancellationToken cancellationToken)
    {
        var facility = await db.Facilities
            .AsNoTracking()
            .Where(f => f.Id == facilityId)
            .Select(f => new { f.Id, f.Name, f.Timezone })
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw AppException.FromError(CatalogErrors.FacilityNotFound);

        var tz = TimeZoneHelper.ResolveTimeZone(facility.Timezone, defaultTimezone);
        var facilityToday = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, tz).DateTime);
        var targetDate = requestedDate ?? facilityToday;

        var localStart = targetDate.ToDateTime(TimeOnly.MinValue);
        var localEnd = targetDate.AddDays(1).ToDateTime(TimeOnly.MinValue);
        var dayStart = new DateTimeOffset(localStart, tz.GetUtcOffset(localStart));
        var dayEnd = new DateTimeOffset(localEnd, tz.GetUtcOffset(localEnd));

        // 1. Shifts scheduled for the requested local date (non-cancelled) and their non-absent staff assignments.
        var shiftsOnDateRaw = await db.StaffShifts
            .AsNoTracking()
            .Include(s => s.ShiftAssignments)
            .Where(s => s.FacilityId == facilityId
                     && s.Status != StaffShiftStatusConstants.Cancelled
                     && s.StartsAt < dayEnd
                     && s.EndsAt > dayStart)
            .OrderBy(s => s.StartsAt)
            .ThenBy(s => s.Id)
            .ToListAsync(cancellationToken);

        var slots = shiftsOnDateRaw.Select(s =>
        {
            var assignedCount = s.ShiftAssignments
                .Count(sa => !string.Equals(sa.Status, ShiftAssignmentStatusConstants.Absent, StringComparison.OrdinalIgnoreCase));

            var isRunningNow = s.Status != StaffShiftStatusConstants.Completed
                               && s.StartsAt <= now
                               && s.EndsAt > now;

            var activeCheckedInCount = isRunningNow
                ? s.ShiftAssignments.Count(sa =>
                    string.Equals(sa.Status, ShiftAssignmentStatusConstants.CheckedIn, StringComparison.OrdinalIgnoreCase)
                    && sa.CheckInAt.HasValue
                    && !sa.CheckOutAt.HasValue)
                : 0;

            return new ShiftCoverageSlotDto(
                ShiftId: s.Id,
                ShiftName: s.ShiftName,
                StartsAt: s.StartsAt,
                EndsAt: s.EndsAt,
                ShiftStatus: s.Status,
                AssignedStaffCount: assignedCount,
                ActiveCheckedInStaffCount: activeCheckedInCount);
        }).ToList();

        var assignedShiftsOnDate = slots.Where(s => s.AssignedStaffCount > 0).ToList();
        var hasAssignedShiftOnDate = assignedShiftsOnDate.Count > 0;
        var assignedStaffCountOnDate = shiftsOnDateRaw
            .SelectMany(s => s.ShiftAssignments)
            .Where(sa => !string.Equals(sa.Status, ShiftAssignmentStatusConstants.Absent, StringComparison.OrdinalIgnoreCase))
            .Select(sa => sa.EmployeeId)
            .Distinct()
            .Count();

        // 2. Staff ACTUALLY checked in on an active shift RIGHT NOW (independent of requestedDate).
        var activeCheckedInEmployeeIds = await db.ShiftAssignments
            .AsNoTracking()
            .Where(sa => sa.Shift.FacilityId == facilityId
                      && sa.Shift.Status != StaffShiftStatusConstants.Cancelled
                      && sa.Shift.Status != StaffShiftStatusConstants.Completed
                      && sa.Shift.StartsAt <= now
                      && sa.Shift.EndsAt > now
                      && sa.Status == ShiftAssignmentStatusConstants.CheckedIn
                      && sa.CheckInAt != null
                      && sa.CheckOutAt == null)
            .Select(sa => sa.EmployeeId)
            .Distinct()
            .ToListAsync(cancellationToken);

        var activeStaffNowCount = activeCheckedInEmployeeIds.Count;
        var hasActiveStaffNow = activeStaffNowCount > 0;

        string? warningCode = null;
        string? warningMessage = null;

        if (!hasAssignedShiftOnDate)
        {
            warningCode = CheckInCoverageWarningConstants.NoAssignedShiftOnDateCode;
            warningMessage = CheckInCoverageWarningConstants.NoAssignedShiftOnDateMessage;
        }
        else if (targetDate == facilityToday && !hasActiveStaffNow)
        {
            warningCode = CheckInCoverageWarningConstants.NoActiveStaffOnShiftNowCode;
            warningMessage = CheckInCoverageWarningConstants.NoActiveStaffOnShiftNowMessage;
        }

        return new FacilityShiftCoverageDto(
            FacilityId: facility.Id,
            FacilityName: facility.Name,
            FacilityTimezone: string.IsNullOrWhiteSpace(facility.Timezone)
                ? (defaultTimezone ?? RentalDefaults.DefaultTimezone)
                : facility.Timezone,
            Date: targetDate,
            EvaluatedAt: now,
            HasAssignedShiftOnDate: hasAssignedShiftOnDate,
            AssignedShiftCountOnDate: assignedShiftsOnDate.Count,
            AssignedStaffCountOnDate: assignedStaffCountOnDate,
            HasActiveStaffOnShiftNow: hasActiveStaffNow,
            ActiveStaffOnShiftNowCount: activeStaffNowCount,
            WarningCode: warningCode,
            WarningMessage: warningMessage,
            ShiftsOnDate: slots);
    }
}
