using ThreeKnightStorage.Contracts.Common;
using ThreeKnightStorage.Contracts.Customer.Facilities;
using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Application.Interfaces;

public interface ICustomerCatalogService
{
    Task<IReadOnlyList<FacilitySummaryDto>> GetFacilitiesAsync(CancellationToken cancellationToken = default);
    Task<PagedResult<FacilitySummaryDto>> GetFacilitiesPagedAsync(string? city = null, string? search = null, int page = PaginationConstants.DefaultPageNumber, int pageSize = PaginationConstants.DefaultPageSize, CancellationToken cancellationToken = default);
    Task<FacilityDetailDto?> GetFacilityAsync(long id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<UnitTypeDto>> GetUnitTypesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AvailableUnitDto>> GetAvailableUnitsAsync(long? facilityId, long? unitTypeId, long? facilityAreaId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AvailableUnitDto>> GetAvailableUnitsAsync(long facilityId, long? unitTypeId, long? areaId, DateOnly? startDate, int durationMonths = 1, CancellationToken cancellationToken = default);
    Task<PricingCalculationDto> CalculatePricingAsync(CalculatePricingRequest request, CancellationToken cancellationToken = default);
    Task<FacilityShiftCoverageDto> GetFacilityShiftCoverageAsync(long facilityId, DateOnly? date = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CustomerAvailablePromotionDto>> GetAvailablePromotionsAsync(
        long? customerId = null,
        long? facilityId = null,
        long? unitTypeId = null,
        int? durationMonths = null,
        bool includeAll = false,
        CancellationToken cancellationToken = default);
}
