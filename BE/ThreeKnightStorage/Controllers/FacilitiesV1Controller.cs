using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Contracts.Common;
using ThreeKnightStorage.Contracts.Customer.Facilities;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;

namespace ThreeKnightStorage.Controllers;

[ApiController]
public sealed class FacilitiesV1Controller(
    ICustomerCatalogService catalog,
    IPricingEngine pricingEngine) : ControllerBase
{
    [HttpGet("api/v1/facilities")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<FacilitySummaryDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetFacilities(
        [FromQuery] string? city,
        [FromQuery] string? search,
        [FromQuery] int page = PaginationConstants.DefaultPageNumber,
        [FromQuery] int pageSize = PaginationConstants.DefaultPageSize,
        CancellationToken ct = default)
    {
        var result = await catalog.GetFacilitiesPagedAsync(city, search, page, pageSize, ct);
        return Ok(ApiResponse<PagedResult<FacilitySummaryDto>>.Ok(result));
    }

    [HttpGet("api/v1/facilities/{facilityId:long}")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ApiResponse<FacilityDetailDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetFacility(long facilityId, CancellationToken ct)
    {
        var result = await catalog.GetFacilityAsync(facilityId, ct)
            ?? throw AppException.FromError(CatalogErrors.FacilityNotFound);
        return Ok(ApiResponse<FacilityDetailDto>.Ok(result));
    }

    [HttpGet("api/v1/facilities/{facilityId:long}/shift-coverage")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ApiResponse<FacilityShiftCoverageDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetFacilityShiftCoverage(
        long facilityId,
        [FromQuery] DateOnly? date,
        CancellationToken ct = default)
    {
        var result = await catalog.GetFacilityShiftCoverageAsync(facilityId, date, ct);
        return Ok(ApiResponse<FacilityShiftCoverageDto>.Ok(result));
    }

    [HttpGet("api/v1/unit-types")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<UnitTypeDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetUnitTypes(CancellationToken ct)
    {
        var result = await catalog.GetUnitTypesAsync(ct);
        return Ok(ApiResponse<IReadOnlyList<UnitTypeDto>>.Ok(result));
    }

    [HttpGet("api/v1/facilities/{facilityId:long}/units/available")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<AvailableUnitDto>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GetAvailableUnits(
        long facilityId,
        [FromQuery] long? unitTypeId,
        [FromQuery] long? areaId,
        [FromQuery] DateOnly? startDate,
        [FromQuery] int durationMonths = 1,
        CancellationToken ct = default)
    {
        var result = await catalog.GetAvailableUnitsAsync(facilityId, unitTypeId, areaId, startDate, durationMonths, ct);
        return Ok(ApiResponse<IReadOnlyList<AvailableUnitDto>>.Ok(result));
    }

    [HttpPost("api/v1/pricing/quote")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ApiResponse<PricingQuoteDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Quote(
        [FromBody] PricingQuoteRequest request,
        CancellationToken ct)
    {
        long? customerId = long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var parsedId)
            ? parsedId
            : null;
        var result = await pricingEngine.CalculateQuoteAsync(request, customerId, lockPromotionRow: false, throwConflictOnPromotionLimit: false, ct);
        return Ok(ApiResponse<PricingQuoteDto>.Ok(result));
    }

    [HttpGet("api/v1/promotions/available")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<CustomerAvailablePromotionDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAvailablePromotions(
        [FromQuery] long? facilityId,
        [FromQuery] long? unitTypeId,
        [FromQuery] int? durationMonths,
        [FromQuery] bool includeAll = false,
        CancellationToken ct = default)
    {
        long? customerId = long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var parsedId)
            ? parsedId
            : null;
        var result = await catalog.GetAvailablePromotionsAsync(customerId, facilityId, unitTypeId, durationMonths, includeAll, ct);
        return Ok(ApiResponse<IReadOnlyList<CustomerAvailablePromotionDto>>.Ok(result, "Retrieved available promotions successfully."));
    }
}
