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

    public Task<StoredItemDto> VerifyStoredItemAsync(
        long employeeUserId,
        long agreementId,
        long itemId,
        VerifyStoredItemRequest request,
        CancellationToken cancellationToken = default) =>
        throw AppException.FromError(StoredItemErrors.FeatureDecommissioned);
}
