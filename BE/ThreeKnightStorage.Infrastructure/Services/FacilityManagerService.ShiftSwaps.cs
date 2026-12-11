using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ThreeKnightStorage.Contracts.Staff;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;

namespace ThreeKnightStorage.Infrastructure.Services;

public partial class FacilityManagerService
{
    private static readonly JsonSerializerOptions ShiftSwapAuditJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public async Task<IReadOnlyList<ShiftSwapRequestDto>> GetShiftSwapRequestsAsync(
        long facilityId,
        string? status,
        long currentUserId,
        bool isSystemAdmin,
        CancellationToken cancellationToken = default)
    {
        await EnsureFacilityAccessAsync(facilityId, currentUserId, isSystemAdmin, cancellationToken);

        var query = FacilityStaffService.BuildShiftSwapQuery(_dbContext)
            .AsNoTracking()
            .Where(s => s.FacilityId == facilityId);

        if (!string.IsNullOrWhiteSpace(status))
        {
            var normalized = status.Trim().ToLowerInvariant();
            query = query.Where(s => s.Status == normalized);
        }

        var list = await query
            .OrderByDescending(s => s.CreatedAt)
            .ThenByDescending(s => s.Id)
            .ToListAsync(cancellationToken);

        return list.Select(FacilityStaffService.MapShiftSwapToDto).ToList();
    }

    public async Task<ShiftSwapRequestDto> DecideShiftSwapRequestAsync(
        long swapRequestId,
        ManagerDecideShiftSwapRequest request,
        long currentUserId,
        bool isSystemAdmin,
        CancellationToken cancellationToken = default)
    {
        var swap = await _dbContext.ShiftSwapRequests
            .FirstOrDefaultAsync(s => s.Id == swapRequestId, cancellationToken)
            ?? throw AppException.FromError(ShiftSwapErrors.NotFound);

        await EnsureFacilityAccessAsync(swap.FacilityId, currentUserId, isSystemAdmin, cancellationToken);

        var decision = request.Decision?.Trim().ToLowerInvariant();
        if (decision != ApprovalDecisionConstants.Approved && decision != ApprovalDecisionConstants.Rejected)
            throw AppException.FromError(ManagerErrors.InvalidDecision);

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note != null && note.Length > ShiftSwapConstants.MaxNoteLength)
            throw AppException.FromError(ShiftSwapErrors.NoteTooLong);

        var now = DateTimeOffset.UtcNow;

        if (decision == ApprovalDecisionConstants.Rejected)
        {
            if (swap.Status != ShiftSwapStatusConstants.PeerAccepted &&
                swap.Status != ShiftSwapStatusConstants.PendingPeer)
            {
                throw AppException.FromError(ShiftSwapErrors.InvalidSwapState);
            }

            swap.Status = ShiftSwapStatusConstants.ManagerRejected;
            swap.ManagerReviewedBy = currentUserId;
            swap.ManagerReviewedAt = now;
            swap.ManagerDecisionNote = note;
            swap.UpdatedAt = now;

            await _dbContext.SaveChangesAsync(cancellationToken);

            var rejectedDto = await FacilityStaffService.BuildShiftSwapQuery(_dbContext)
                .AsNoTracking()
                .FirstAsync(s => s.Id == swap.Id, cancellationToken);
            return FacilityStaffService.MapShiftSwapToDto(rejectedDto);
        }

        // Manager approval strictly requires target peer acceptance first (AC-5.3).
        if (swap.Status == ShiftSwapStatusConstants.PendingPeer)
            throw AppException.FromError(ShiftSwapErrors.PeerApprovalRequired);

        if (swap.Status != ShiftSwapStatusConstants.PeerAccepted)
            throw AppException.FromError(ShiftSwapErrors.InvalidSwapState);

        // Re-validate facility match, shift/assignment status, and two-way overlaps before atomic swap.
        var (_, _, requesterAssignment, targetAssignment) = await FacilityStaffService.ValidateShiftSwapPairAsync(
            _dbContext,
            requesterEmployeeId: swap.RequesterEmployeeId,
            requesterShiftId: swap.RequesterShiftId,
            targetEmployeeId: swap.TargetEmployeeId,
            targetShiftId: swap.TargetShiftId,
            now: now,
            enforceCutoffHours: null,
            excludeSwapRequestId: swap.Id,
            cancellationToken: cancellationToken);

        var oldValues = JsonSerializer.Serialize(new
        {
            swapId = swap.Id,
            status = swap.Status,
            requesterShiftId = swap.RequesterShiftId,
            requesterEmployeeId = swap.RequesterEmployeeId,
            targetShiftId = swap.TargetShiftId,
            targetEmployeeId = swap.TargetEmployeeId
        }, ShiftSwapAuditJsonOptions);

        // Execute the 1-1 assignment swap and approval status update atomically inside a single transaction.
        await using var transaction = _dbContext.Database.IsRelational()
            ? await _dbContext.Database.BeginTransactionAsync(cancellationToken)
            : null;
        try
        {
            _dbContext.ShiftAssignments.Remove(requesterAssignment);
            _dbContext.ShiftAssignments.Remove(targetAssignment);

            _dbContext.ShiftAssignments.Add(new ShiftAssignment
            {
                ShiftId = swap.RequesterShiftId,
                EmployeeId = swap.TargetEmployeeId,
                DutyRole = requesterAssignment.DutyRole,
                Status = ShiftAssignmentStatusConstants.Scheduled,
                CheckInAt = null,
                CheckOutAt = null
            });

            _dbContext.ShiftAssignments.Add(new ShiftAssignment
            {
                ShiftId = swap.TargetShiftId,
                EmployeeId = swap.RequesterEmployeeId,
                DutyRole = targetAssignment.DutyRole,
                Status = ShiftAssignmentStatusConstants.Scheduled,
                CheckInAt = null,
                CheckOutAt = null
            });

            swap.Status = ShiftSwapStatusConstants.ManagerApproved;
            swap.ManagerReviewedBy = currentUserId;
            swap.ManagerReviewedAt = now;
            swap.ManagerDecisionNote = note;
            swap.UpdatedAt = now;

            _dbContext.AuditLogs.Add(new AuditLog
            {
                ActorUserId = currentUserId,
                ActorRole = RoleConstants.FacilityManager,
                EntitySchema = AdminConstants.DefaultAuditSchema,
                EntityType = AuditEntityTypeConstants.ShiftSwapRequest,
                EntityId = swap.Id.ToString(),
                Action = AuditActionConstants.UpdateStatus,
                OldValues = oldValues,
                NewValues = JsonSerializer.Serialize(new
                {
                    swapId = swap.Id,
                    status = swap.Status,
                    swappedAssignments = new[]
                    {
                        new { shiftId = swap.RequesterShiftId, employeeId = swap.TargetEmployeeId },
                        new { shiftId = swap.TargetShiftId, employeeId = swap.RequesterEmployeeId }
                    },
                    managerDecisionNote = note
                }, ShiftSwapAuditJsonOptions),
                OccurredAt = now
            });

            await _dbContext.SaveChangesAsync(cancellationToken);

            if (transaction != null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
        }
        catch
        {
            if (transaction != null)
            {
                await transaction.RollbackAsync(cancellationToken);
            }
            _dbContext.ChangeTracker.Clear();
            throw;
        }

        var approvedDto = await FacilityStaffService.BuildShiftSwapQuery(_dbContext)
            .AsNoTracking()
            .FirstAsync(s => s.Id == swap.Id, cancellationToken);
        return FacilityStaffService.MapShiftSwapToDto(approvedDto);
    }
}
