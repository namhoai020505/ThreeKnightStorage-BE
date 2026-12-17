using Microsoft.EntityFrameworkCore;
using ThreeKnightStorage.Contracts.Staff;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Persistence;

namespace ThreeKnightStorage.Infrastructure.Services;

public partial class FacilityStaffService
{
    public async Task<IReadOnlyList<ShiftSwapCandidateDto>> GetShiftSwapCandidatesAsync(
        long employeeUserId,
        long requesterShiftId,
        bool sameDayOnly = true,
        CancellationToken cancellationToken = default)
    {
        var requester = await GetEmployeeProfileAsync(employeeUserId, cancellationToken);

        var requesterShift = await _dbContext.StaffShifts
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == requesterShiftId, cancellationToken)
            ?? throw AppException.FromError(ManagerErrors.ShiftNotFound);

        await EnsureStrictFacilityAccessAsync(requester.UserId, requesterShift.FacilityId, cancellationToken);

        var hasRequesterAssignment = await _dbContext.ShiftAssignments
            .AsNoTracking()
            .AnyAsync(
                sa => sa.ShiftId == requesterShift.Id
                      && sa.EmployeeId == requester.UserId
                      && sa.Status == ShiftAssignmentStatusConstants.Scheduled,
                cancellationToken);

        if (!hasRequesterAssignment)
            return Array.Empty<ShiftSwapCandidateDto>();

        var now = DateTimeOffset.UtcNow;
        var cutoffHours = Math.Max(1, _shiftSwapSettings.CutoffHours);
        var minAllowedStart = now.AddHours(cutoffHours);

        if (requesterShift.Status is StaffShiftStatusConstants.Cancelled or StaffShiftStatusConstants.Completed ||
            requesterShift.StartsAt < minAllowedStart)
        {
            return Array.Empty<ShiftSwapCandidateDto>();
        }

        var facilityId = requesterShift.FacilityId;
        var shiftUtcDate = requesterShift.StartsAt.UtcDateTime.Date;
        var rangeStart = sameDayOnly
            ? new DateTimeOffset(shiftUtcDate, TimeSpan.Zero)
            : new DateTimeOffset(shiftUtcDate.AddDays(-3), TimeSpan.Zero);
        var rangeEnd = sameDayOnly
            ? new DateTimeOffset(shiftUtcDate.AddDays(1), TimeSpan.Zero)
            : new DateTimeOffset(shiftUtcDate.AddDays(14), TimeSpan.Zero);

        var rawCandidates = await _dbContext.ShiftAssignments
            .AsNoTracking()
            .Include(sa => sa.Shift)
            .Include(sa => sa.Employee)
            .Where(sa => sa.Shift.FacilityId == facilityId
                         && sa.ShiftId != requesterShift.Id
                         && sa.EmployeeId != requester.UserId
                         && sa.Status == ShiftAssignmentStatusConstants.Scheduled
                         && sa.Shift.Status != StaffShiftStatusConstants.Cancelled
                         && sa.Shift.Status != StaffShiftStatusConstants.Completed
                         && sa.Shift.StartsAt >= rangeStart
                         && sa.Shift.StartsAt < rangeEnd
                         && sa.Shift.StartsAt >= minAllowedStart
                         && sa.Employee.EmploymentStatus == EmploymentStatusConstants.Active)
            .ToListAsync(cancellationToken);

        if (rawCandidates.Count == 0)
            return Array.Empty<ShiftSwapCandidateDto>();

        var candidateEmployeeIds = rawCandidates.Select(c => c.EmployeeId).Distinct().ToList();
        var candidateShiftIds = rawCandidates.Select(c => c.ShiftId).Distinct().ToList();

        // Active facility assignments covering both directions
        var facilityAssignments = await _dbContext.StaffFacilityAssignments
            .AsNoTracking()
            .Where(sfa => sfa.FacilityId == facilityId
                          && (sfa.EmployeeId == requester.UserId || candidateEmployeeIds.Contains(sfa.EmployeeId)))
            .ToListAsync(cancellationToken);

        // Existing assignments of requester and candidate colleagues for cross-assignment & two-way overlap checks
        var relevantEmployeeIds = candidateEmployeeIds.Append(requester.UserId).Distinct().ToList();
        var activeAssignments = await _dbContext.ShiftAssignments
            .AsNoTracking()
            .Include(sa => sa.Shift)
            .Where(sa => relevantEmployeeIds.Contains(sa.EmployeeId)
                         && sa.Shift.Status != StaffShiftStatusConstants.Cancelled
                         && sa.Status != ShiftAssignmentStatusConstants.Absent)
            .Select(sa => new
            {
                sa.EmployeeId,
                sa.ShiftId,
                sa.Shift.StartsAt,
                sa.Shift.EndsAt
            })
            .ToListAsync(cancellationToken);

        // Open swaps involving requester shift or any candidate shift
        var openSwaps = await _dbContext.ShiftSwapRequests
            .AsNoTracking()
            .Where(s => (s.Status == ShiftSwapStatusConstants.PendingPeer || s.Status == ShiftSwapStatusConstants.PeerAccepted)
                        && (s.RequesterShiftId == requesterShift.Id
                            || s.TargetShiftId == requesterShift.Id
                            || candidateShiftIds.Contains(s.RequesterShiftId)
                            || candidateShiftIds.Contains(s.TargetShiftId)))
            .Select(s => new
            {
                s.RequesterShiftId,
                s.RequesterEmployeeId,
                s.TargetShiftId,
                s.TargetEmployeeId
            })
            .ToListAsync(cancellationToken);

        var requesterLockedInOpenSwap = openSwaps.Any(s =>
            (s.RequesterShiftId == requesterShift.Id && s.RequesterEmployeeId == requester.UserId) ||
            (s.TargetShiftId == requesterShift.Id && s.TargetEmployeeId == requester.UserId));
        if (requesterLockedInOpenSwap)
            return Array.Empty<ShiftSwapCandidateDto>();

        var requesterFacilityWindows = facilityAssignments
            .Where(sfa => sfa.EmployeeId == requester.UserId)
            .ToList();
        var requesterOtherShifts = activeAssignments
            .Where(a => a.EmployeeId == requester.UserId && a.ShiftId != requesterShift.Id)
            .ToList();

        var results = new List<ShiftSwapCandidateDto>();
        foreach (var cand in rawCandidates)
        {
            var targetShift = cand.Shift;

            // Both employees must have active facility assignment covering the swapped shift
            var requesterCoversTarget = requesterFacilityWindows.Any(w =>
                w.StartsAt <= targetShift.StartsAt && (w.EndsAt == null || targetShift.StartsAt < w.EndsAt));
            if (!requesterCoversTarget)
                continue;

            var targetCoversRequester = facilityAssignments.Any(w =>
                w.EmployeeId == cand.EmployeeId
                && w.StartsAt <= requesterShift.StartsAt
                && (w.EndsAt == null || requesterShift.StartsAt < w.EndsAt));
            if (!targetCoversRequester)
                continue;

            // Neither employee may already be assigned to the shift they would receive
            var requesterAlreadyOnTarget = requesterOtherShifts.Any(a => a.ShiftId == cand.ShiftId);
            var targetAlreadyOnRequester = activeAssignments.Any(a =>
                a.EmployeeId == cand.EmployeeId && a.ShiftId == requesterShift.Id);
            if (requesterAlreadyOnTarget || targetAlreadyOnRequester)
                continue;

            // Two-way time overlap check
            var requesterOverlapsTarget = requesterOtherShifts.Any(a =>
                a.ShiftId != cand.ShiftId
                && a.StartsAt < targetShift.EndsAt
                && a.EndsAt > targetShift.StartsAt);
            if (requesterOverlapsTarget)
                continue;

            var targetOverlapsRequester = activeAssignments.Any(a =>
                a.EmployeeId == cand.EmployeeId
                && a.ShiftId != cand.ShiftId
                && a.ShiftId != requesterShift.Id
                && a.StartsAt < requesterShift.EndsAt
                && a.EndsAt > requesterShift.StartsAt);
            if (targetOverlapsRequester)
                continue;

            // Candidate assignment must not already be in an open swap
            var candidateLocked = openSwaps.Any(s =>
                (s.RequesterShiftId == cand.ShiftId && s.RequesterEmployeeId == cand.EmployeeId) ||
                (s.TargetShiftId == cand.ShiftId && s.TargetEmployeeId == cand.EmployeeId));
            if (candidateLocked)
                continue;

            results.Add(new ShiftSwapCandidateDto(
                EmployeeId: cand.EmployeeId,
                EmployeeCode: cand.Employee?.EmployeeCode ?? string.Empty,
                EmployeeName: cand.Employee?.FullName ?? $"Staff #{cand.EmployeeId}",
                ShiftId: cand.ShiftId,
                ShiftName: targetShift.ShiftName,
                StartsAt: targetShift.StartsAt,
                EndsAt: targetShift.EndsAt,
                DutyRole: cand.DutyRole
            ));
        }

        return results
            .OrderBy(c => c.StartsAt)
            .ThenBy(c => c.EmployeeName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.ShiftId)
            .ToList();
    }

    public async Task<IReadOnlyList<ShiftSwapRequestDto>> GetShiftSwapRequestsAsync(
        long employeeUserId,
        long? facilityId = null,
        string? status = null,
        CancellationToken cancellationToken = default)
    {
        var employee = await GetEmployeeProfileAsync(employeeUserId, cancellationToken);

        var query = BuildShiftSwapQuery(_dbContext)
            .AsNoTracking()
            .Where(s => s.RequesterEmployeeId == employee.UserId || s.TargetEmployeeId == employee.UserId);

        if (facilityId.HasValue)
        {
            await EnsureStrictFacilityAccessAsync(employeeUserId, facilityId.Value, cancellationToken);
            query = query.Where(s => s.FacilityId == facilityId.Value);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            var normalized = status.Trim().ToLowerInvariant();
            query = query.Where(s => s.Status == normalized);
        }

        var list = await query
            .OrderByDescending(s => s.CreatedAt)
            .ThenByDescending(s => s.Id)
            .ToListAsync(cancellationToken);

        return list.Select(MapShiftSwapToDto).ToList();
    }

    public async Task<ShiftSwapRequestDto> CreateShiftSwapRequestAsync(
        long employeeUserId,
        CreateShiftSwapRequest request,
        CancellationToken cancellationToken = default)
    {
        var requester = await GetEmployeeProfileAsync(employeeUserId, cancellationToken);

        if (request.TargetEmployeeId <= 0 || request.TargetEmployeeId == requester.UserId)
            throw AppException.FromError(ShiftSwapErrors.CannotSwapWithSelf);

        if (request.RequesterShiftId <= 0 || request.TargetShiftId <= 0 || request.RequesterShiftId == request.TargetShiftId)
            throw AppException.FromError(ShiftSwapErrors.SameShiftNotAllowed);

        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if (reason != null && reason.Length > ShiftSwapConstants.MaxNoteLength)
            throw AppException.FromError(ShiftSwapErrors.NoteTooLong);

        var now = DateTimeOffset.UtcNow;
        var cutoffHours = Math.Max(1, _shiftSwapSettings.CutoffHours);

        var (requesterShift, targetShift, _, _) = await ValidateShiftSwapPairAsync(
            _dbContext,
            requesterEmployeeId: requester.UserId,
            requesterShiftId: request.RequesterShiftId,
            targetEmployeeId: request.TargetEmployeeId,
            targetShiftId: request.TargetShiftId,
            now: now,
            enforceCutoffHours: cutoffHours,
            excludeSwapRequestId: null,
            cancellationToken: cancellationToken);

        // Enforce strict facility access for the requester on the shift's facility.
        await EnsureStrictFacilityAccessAsync(requester.UserId, requesterShift.FacilityId, cancellationToken);

        // Ensure no other open swap request already involves either shift assignment.
        var hasOpenSwap = await _dbContext.ShiftSwapRequests.AnyAsync(
            s => (s.Status == ShiftSwapStatusConstants.PendingPeer || s.Status == ShiftSwapStatusConstants.PeerAccepted)
                 && ((s.RequesterShiftId == requesterShift.Id && s.RequesterEmployeeId == requester.UserId)
                     || (s.TargetShiftId == requesterShift.Id && s.TargetEmployeeId == requester.UserId)
                     || (s.RequesterShiftId == targetShift.Id && s.RequesterEmployeeId == request.TargetEmployeeId)
                     || (s.TargetShiftId == targetShift.Id && s.TargetEmployeeId == request.TargetEmployeeId)),
            cancellationToken);

        if (hasOpenSwap)
            throw AppException.FromError(ShiftSwapErrors.OpenSwapAlreadyExists);

        var swap = new ShiftSwapRequest
        {
            FacilityId = requesterShift.FacilityId,
            RequesterEmployeeId = requester.UserId,
            RequesterShiftId = requesterShift.Id,
            TargetEmployeeId = request.TargetEmployeeId,
            TargetShiftId = targetShift.Id,
            Status = ShiftSwapStatusConstants.PendingPeer,
            Reason = reason,
            CreatedAt = now,
            UpdatedAt = now
        };

        _dbContext.ShiftSwapRequests.Add(swap);
        await _dbContext.SaveChangesAsync(cancellationToken);

        var loaded = await BuildShiftSwapQuery(_dbContext)
            .AsNoTracking()
            .FirstAsync(s => s.Id == swap.Id, cancellationToken);
        return MapShiftSwapToDto(loaded);
    }

    public async Task<ShiftSwapRequestDto> RespondShiftSwapRequestAsync(
        long employeeUserId,
        long swapRequestId,
        RespondShiftSwapRequest request,
        CancellationToken cancellationToken = default)
    {
        var employee = await GetEmployeeProfileAsync(employeeUserId, cancellationToken);

        var swap = await _dbContext.ShiftSwapRequests
            .FirstOrDefaultAsync(s => s.Id == swapRequestId, cancellationToken)
            ?? throw AppException.FromError(ShiftSwapErrors.NotFound);

        if (swap.TargetEmployeeId != employee.UserId)
            throw AppException.FromError(ShiftSwapErrors.NotTargetEmployee);

        await EnsureStrictFacilityAccessAsync(employee.UserId, swap.FacilityId, cancellationToken);

        if (swap.Status != ShiftSwapStatusConstants.PendingPeer)
            throw AppException.FromError(ShiftSwapErrors.InvalidSwapState);

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note != null && note.Length > ShiftSwapConstants.MaxNoteLength)
            throw AppException.FromError(ShiftSwapErrors.NoteTooLong);

        var now = DateTimeOffset.UtcNow;

        if (request.Accept)
        {
            await ValidateShiftSwapPairAsync(
                _dbContext,
                requesterEmployeeId: swap.RequesterEmployeeId,
                requesterShiftId: swap.RequesterShiftId,
                targetEmployeeId: swap.TargetEmployeeId,
                targetShiftId: swap.TargetShiftId,
                now: now,
                enforceCutoffHours: null,
                excludeSwapRequestId: swap.Id,
                cancellationToken: cancellationToken);

            swap.Status = ShiftSwapStatusConstants.PeerAccepted;
        }
        else
        {
            swap.Status = ShiftSwapStatusConstants.PeerRejected;
        }

        swap.PeerRespondedAt = now;
        swap.PeerResponseNote = note;
        swap.UpdatedAt = now;

        await _dbContext.SaveChangesAsync(cancellationToken);

        var loaded = await BuildShiftSwapQuery(_dbContext)
            .AsNoTracking()
            .FirstAsync(s => s.Id == swap.Id, cancellationToken);
        return MapShiftSwapToDto(loaded);
    }

    public async Task<ShiftSwapRequestDto> CancelShiftSwapRequestAsync(
        long employeeUserId,
        long swapRequestId,
        CancellationToken cancellationToken = default)
    {
        var employee = await GetEmployeeProfileAsync(employeeUserId, cancellationToken);

        var swap = await _dbContext.ShiftSwapRequests
            .FirstOrDefaultAsync(s => s.Id == swapRequestId, cancellationToken)
            ?? throw AppException.FromError(ShiftSwapErrors.NotFound);

        if (swap.RequesterEmployeeId != employee.UserId)
            throw AppException.FromError(ShiftSwapErrors.NotRequesterEmployee);

        if (swap.Status != ShiftSwapStatusConstants.PendingPeer &&
            swap.Status != ShiftSwapStatusConstants.PeerAccepted)
        {
            throw AppException.FromError(ShiftSwapErrors.InvalidSwapState);
        }

        swap.Status = ShiftSwapStatusConstants.Cancelled;
        swap.UpdatedAt = DateTimeOffset.UtcNow;

        await _dbContext.SaveChangesAsync(cancellationToken);

        var loaded = await BuildShiftSwapQuery(_dbContext)
            .AsNoTracking()
            .FirstAsync(s => s.Id == swap.Id, cancellationToken);
        return MapShiftSwapToDto(loaded);
    }

    internal static IQueryable<ShiftSwapRequest> BuildShiftSwapQuery(ThreeKnightStorageDbContext dbContext) =>
        dbContext.ShiftSwapRequests
            .Include(s => s.Facility)
            .Include(s => s.RequesterEmployee)
            .Include(s => s.TargetEmployee)
            .Include(s => s.RequesterShift)
            .Include(s => s.TargetShift)
            .Include(s => s.ManagerReviewedByNavigation!)
                .ThenInclude(u => u.EmployeeProfile);

    internal static ShiftSwapRequestDto MapShiftSwapToDto(ShiftSwapRequest s) => new(
        Id: s.Id,
        FacilityId: s.FacilityId,
        FacilityName: s.Facility?.Name ?? string.Empty,
        RequesterEmployeeId: s.RequesterEmployeeId,
        RequesterEmployeeCode: s.RequesterEmployee?.EmployeeCode ?? string.Empty,
        RequesterEmployeeName: s.RequesterEmployee?.FullName ?? string.Empty,
        RequesterShiftId: s.RequesterShiftId,
        RequesterShiftName: s.RequesterShift?.ShiftName ?? string.Empty,
        RequesterShiftStartsAt: s.RequesterShift?.StartsAt ?? default,
        RequesterShiftEndsAt: s.RequesterShift?.EndsAt ?? default,
        TargetEmployeeId: s.TargetEmployeeId,
        TargetEmployeeCode: s.TargetEmployee?.EmployeeCode ?? string.Empty,
        TargetEmployeeName: s.TargetEmployee?.FullName ?? string.Empty,
        TargetShiftId: s.TargetShiftId,
        TargetShiftName: s.TargetShift?.ShiftName ?? string.Empty,
        TargetShiftStartsAt: s.TargetShift?.StartsAt ?? default,
        TargetShiftEndsAt: s.TargetShift?.EndsAt ?? default,
        Status: s.Status,
        Reason: s.Reason,
        PeerRespondedAt: s.PeerRespondedAt,
        PeerResponseNote: s.PeerResponseNote,
        ManagerReviewedBy: s.ManagerReviewedBy,
        ManagerReviewedByName: s.ManagerReviewedByNavigation?.EmployeeProfile?.FullName
                               ?? s.ManagerReviewedByNavigation?.Email,
        ManagerReviewedAt: s.ManagerReviewedAt,
        ManagerDecisionNote: s.ManagerDecisionNote,
        CreatedAt: s.CreatedAt,
        UpdatedAt: s.UpdatedAt
    );

    internal static async Task<(
        StaffShift RequesterShift,
        StaffShift TargetShift,
        ShiftAssignment RequesterAssignment,
        ShiftAssignment TargetAssignment)> ValidateShiftSwapPairAsync(
        ThreeKnightStorageDbContext dbContext,
        long requesterEmployeeId,
        long requesterShiftId,
        long targetEmployeeId,
        long targetShiftId,
        DateTimeOffset now,
        int? enforceCutoffHours,
        long? excludeSwapRequestId,
        CancellationToken cancellationToken)
    {
        if (requesterEmployeeId == targetEmployeeId)
            throw AppException.FromError(ShiftSwapErrors.CannotSwapWithSelf);

        if (requesterShiftId == targetShiftId)
            throw AppException.FromError(ShiftSwapErrors.SameShiftNotAllowed);

        var requesterShift = await dbContext.StaffShifts
            .FirstOrDefaultAsync(s => s.Id == requesterShiftId, cancellationToken)
            ?? throw AppException.FromError(ManagerErrors.ShiftNotFound);

        var targetShift = await dbContext.StaffShifts
            .FirstOrDefaultAsync(s => s.Id == targetShiftId, cancellationToken)
            ?? throw AppException.FromError(ManagerErrors.ShiftNotFound);

        if (requesterShift.FacilityId != targetShift.FacilityId)
            throw AppException.FromError(ShiftSwapErrors.DifferentFacilityNotAllowed);

        if (requesterShift.Status is StaffShiftStatusConstants.Cancelled or StaffShiftStatusConstants.Completed ||
            targetShift.Status is StaffShiftStatusConstants.Cancelled or StaffShiftStatusConstants.Completed ||
            requesterShift.StartsAt <= now ||
            targetShift.StartsAt <= now)
        {
            throw AppException.FromError(ShiftSwapErrors.ShiftNotEligibleForSwap);
        }

        if (enforceCutoffHours.HasValue)
        {
            var minAllowedStart = now.AddHours(enforceCutoffHours.Value);
            if (requesterShift.StartsAt < minAllowedStart || targetShift.StartsAt < minAllowedStart)
                throw AppException.FromError(ShiftSwapErrors.CutoffDeadlinePassedFor(enforceCutoffHours.Value));
        }

        var facilityId = requesterShift.FacilityId;

        var requesterProfile = await dbContext.EmployeeProfiles
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.UserId == requesterEmployeeId, cancellationToken)
            ?? throw AppException.FromError(StaffErrors.EmployeeProfileNotFound);

        var targetProfile = await dbContext.EmployeeProfiles
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.UserId == targetEmployeeId, cancellationToken)
            ?? throw AppException.FromError(ShiftSwapErrors.TargetEmployeeNotInFacility);

        if (!string.Equals(requesterProfile.EmploymentStatus, EmploymentStatusConstants.Active, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(targetProfile.EmploymentStatus, EmploymentStatusConstants.Active, StringComparison.OrdinalIgnoreCase))
        {
            throw AppException.FromError(ShiftSwapErrors.TargetEmployeeNotInFacility);
        }

        // Match trg_shift_assignments_validate_scope: both employees must have active facility assignments covering the swapped shifts.
        var requesterAssignedForTargetShift = await dbContext.StaffFacilityAssignments.AnyAsync(
            sfa => sfa.EmployeeId == requesterEmployeeId
                && sfa.FacilityId == facilityId
                && sfa.StartsAt <= targetShift.StartsAt
                && (sfa.EndsAt == null || targetShift.StartsAt < sfa.EndsAt),
            cancellationToken);

        if (!requesterAssignedForTargetShift)
            throw AppException.FromError(StaffErrors.StaffNotAssignedToFacility);

        var targetAssignedForRequesterShift = await dbContext.StaffFacilityAssignments.AnyAsync(
            sfa => sfa.EmployeeId == targetEmployeeId
                && sfa.FacilityId == facilityId
                && sfa.StartsAt <= requesterShift.StartsAt
                && (sfa.EndsAt == null || requesterShift.StartsAt < sfa.EndsAt),
            cancellationToken);

        if (!targetAssignedForRequesterShift)
            throw AppException.FromError(ShiftSwapErrors.TargetEmployeeNotInFacility);

        var requesterAssignment = await dbContext.ShiftAssignments
            .FirstOrDefaultAsync(sa => sa.ShiftId == requesterShiftId && sa.EmployeeId == requesterEmployeeId, cancellationToken);
        var targetAssignment = await dbContext.ShiftAssignments
            .FirstOrDefaultAsync(sa => sa.ShiftId == targetShiftId && sa.EmployeeId == targetEmployeeId, cancellationToken);

        if (requesterAssignment == null || targetAssignment == null)
            throw AppException.FromError(ShiftSwapErrors.AssignmentNotScheduled);

        if (!string.Equals(requesterAssignment.Status, ShiftAssignmentStatusConstants.Scheduled, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(targetAssignment.Status, ShiftAssignmentStatusConstants.Scheduled, StringComparison.OrdinalIgnoreCase))
        {
            throw AppException.FromError(ShiftSwapErrors.AssignmentNotScheduled);
        }

        // Neither staff member may already be assigned to the target shift they are about to receive.
        var alreadyAssignedCross = await dbContext.ShiftAssignments.AnyAsync(
            sa => (sa.ShiftId == targetShiftId && sa.EmployeeId == requesterEmployeeId)
               || (sa.ShiftId == requesterShiftId && sa.EmployeeId == targetEmployeeId),
            cancellationToken);

        if (alreadyAssignedCross)
            throw AppException.FromError(ShiftSwapErrors.EmployeeAlreadyAssignedToTargetShift);

        // Two-way overlap check:
        // 1) Requester taking targetShift must not overlap any OTHER active shift of requester (excluding requesterShift being given up).
        var requesterHasOverlap = await dbContext.ShiftAssignments
            .Include(sa => sa.Shift)
            .AnyAsync(sa => sa.EmployeeId == requesterEmployeeId
                         && sa.ShiftId != requesterShiftId
                         && sa.ShiftId != targetShiftId
                         && sa.Shift.Status != StaffShiftStatusConstants.Cancelled
                         && sa.Status != ShiftAssignmentStatusConstants.Absent
                         && sa.Shift.StartsAt < targetShift.EndsAt
                         && sa.Shift.EndsAt > targetShift.StartsAt,
                cancellationToken);

        if (requesterHasOverlap)
            throw AppException.FromError(ManagerErrors.OverlappingShiftAssignment);

        // 2) Target taking requesterShift must not overlap any OTHER active shift of target (excluding targetShift being given up).
        var targetHasOverlap = await dbContext.ShiftAssignments
            .Include(sa => sa.Shift)
            .AnyAsync(sa => sa.EmployeeId == targetEmployeeId
                         && sa.ShiftId != targetShiftId
                         && sa.ShiftId != requesterShiftId
                         && sa.Shift.Status != StaffShiftStatusConstants.Cancelled
                         && sa.Status != ShiftAssignmentStatusConstants.Absent
                         && sa.Shift.StartsAt < requesterShift.EndsAt
                         && sa.Shift.EndsAt > requesterShift.StartsAt,
                cancellationToken);

        if (targetHasOverlap)
            throw AppException.FromError(ManagerErrors.OverlappingShiftAssignment);

        _ = excludeSwapRequestId;
        return (requesterShift, targetShift, requesterAssignment, targetAssignment);
    }
}
