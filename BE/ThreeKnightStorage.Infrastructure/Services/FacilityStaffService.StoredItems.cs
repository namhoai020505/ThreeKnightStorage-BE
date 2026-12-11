using Microsoft.EntityFrameworkCore;
using ThreeKnightStorage.Contracts.Customer.Rentals;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;

namespace ThreeKnightStorage.Infrastructure.Services;

public partial class FacilityStaffService
{
    public async Task<RentalStoredItemsResponseDto> GetAgreementStoredItemsAsync(
        long employeeUserId,
        long agreementId,
        CancellationToken cancellationToken = default)
    {
        var agreement = await _dbContext.RentalAgreements
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == agreementId, cancellationToken)
            ?? throw AppException.FromError(StaffErrors.AgreementNotFound);

        await EnsureStrictFacilityAccessAsync(employeeUserId, agreement.FacilityId, cancellationToken);

        var items = await _dbContext.StoredItems
            .AsNoTracking()
            .Include(i => i.VerifiedByNavigation!)
                .ThenInclude(u => u.EmployeeProfile)
            .Where(i => i.AgreementId == agreementId)
            .OrderByDescending(i => i.DeclaredAt)
            .ToListAsync(cancellationToken);

        var itemDtos = items.Select(CustomerStoredItemService.MapToDto).ToList();

        return new RentalStoredItemsResponseDto(
            AgreementId: agreementId,
            TotalItemsCount: itemDtos.Sum(i => i.Quantity),
            TotalEstimatedValue: itemDtos.Sum(i => (i.EstimatedValue ?? 0m) * i.Quantity),
            Items: itemDtos);
    }

    public async Task<IReadOnlyList<StoredItemHistoryEntryDto>> GetAgreementStoredItemHistoryAsync(
        long employeeUserId,
        long agreementId,
        long? itemId = null,
        CancellationToken cancellationToken = default)
    {
        var agreement = await _dbContext.RentalAgreements
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == agreementId, cancellationToken)
            ?? throw AppException.FromError(StaffErrors.AgreementNotFound);

        await EnsureStrictFacilityAccessAsync(employeeUserId, agreement.FacilityId, cancellationToken);

        return await CustomerStoredItemService.QueryAgreementStoredItemHistoryAsync(
            _dbContext, agreementId, itemId, cancellationToken);
    }

    public async Task<StoredItemDto> VerifyStoredItemAsync(
        long employeeUserId,
        long agreementId,
        long itemId,
        VerifyStoredItemRequest request,
        CancellationToken cancellationToken = default)
    {
        var agreement = await _dbContext.RentalAgreements
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == agreementId, cancellationToken)
            ?? throw AppException.FromError(StaffErrors.AgreementNotFound);

        await EnsureStrictFacilityAccessAsync(employeeUserId, agreement.FacilityId, cancellationToken);

        var trimmedNote = string.IsNullOrWhiteSpace(request.VerificationNote)
            ? null
            : request.VerificationNote.Trim();
        if (trimmedNote != null && trimmedNote.Length > 500)
            throw AppException.FromError(StoredItemErrors.VerificationNoteTooLong);

        var item = await _dbContext.StoredItems
            .Include(i => i.VerifiedByNavigation!)
                .ThenInclude(u => u.EmployeeProfile)
            .FirstOrDefaultAsync(i => i.Id == itemId && i.AgreementId == agreementId, cancellationToken)
            ?? throw AppException.FromError(StoredItemErrors.ItemNotFound);

        Inspection? inspection;
        if (request.InspectionId.HasValue)
        {
            inspection = await _dbContext.Inspections
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    i => i.Id == request.InspectionId.Value && i.AgreementId == agreementId,
                    cancellationToken);

            if (inspection == null)
                throw AppException.FromError(StoredItemErrors.InspectionNotFound);

            if (!string.Equals(inspection.Status, InspectionStatusConstants.Completed, StringComparison.OrdinalIgnoreCase))
                throw AppException.FromError(StoredItemErrors.PhysicalInspectionRequired);
        }
        else
        {
            inspection = await _dbContext.Inspections
                .AsNoTracking()
                .Where(i => i.AgreementId == agreementId
                         && i.Status == InspectionStatusConstants.Completed)
                .OrderByDescending(i => i.InspectedAt ?? i.CreatedAt)
                .ThenByDescending(i => i.Id)
                .FirstOrDefaultAsync(cancellationToken);

            if (inspection == null)
                throw AppException.FromError(StoredItemErrors.PhysicalInspectionRequired);
        }

        var oldValuesJson = CustomerStoredItemService.SerializeItemAuditState(item);
        var now = DateTimeOffset.UtcNow;

        item.VerificationStatus = StoredItemVerificationStatusConstants.Verified;
        item.VerifiedBy = employeeUserId;
        item.VerifiedAt = now;
        item.VerificationNote = trimmedNote;
        item.VerifiedInspectionId = inspection.Id;
        item.UpdatedAt = now;

        var actorRole = await ResolveStaffOrManagerActorRoleAsync(employeeUserId, agreement.FacilityId, cancellationToken);

        _dbContext.AuditLogs.Add(new AuditLog
        {
            ActorUserId = employeeUserId,
            ActorRole = actorRole,
            EntitySchema = AdminConstants.DefaultAuditSchema,
            EntityType = AuditEntityTypeConstants.StoredItem,
            EntityId = item.Id.ToString(),
            Action = AuditActionConstants.Verify,
            OldValues = oldValuesJson,
            NewValues = CustomerStoredItemService.SerializeItemAuditState(item),
            RequestId = StoredItemAuditConstants.BuildAgreementScopeKey(agreementId),
            OccurredAt = now
        });

        await _dbContext.SaveChangesAsync(cancellationToken);

        var verifierName = await _dbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == employeeUserId)
            .Select(u => u.EmployeeProfile != null ? u.EmployeeProfile.FullName : u.Email)
            .FirstOrDefaultAsync(cancellationToken);

        return CustomerStoredItemService.MapToDto(item, verifierName);
    }

    private async Task<string> ResolveStaffOrManagerActorRoleAsync(
        long employeeUserId,
        long facilityId,
        CancellationToken cancellationToken)
    {
        var assignmentRole = await _dbContext.StaffFacilityAssignments
            .AsNoTracking()
            .Where(a => a.EmployeeId == employeeUserId
                     && a.FacilityId == facilityId
                     && (!a.EndsAt.HasValue || a.EndsAt > DateTimeOffset.UtcNow))
            .Select(a => a.AssignmentRole)
            .FirstOrDefaultAsync(cancellationToken);

        return string.IsNullOrWhiteSpace(assignmentRole)
            ? RoleConstants.FacilityStaff
            : assignmentRole;
    }
}
