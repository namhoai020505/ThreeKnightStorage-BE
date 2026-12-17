using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Contracts.Admin;
using ThreeKnightStorage.Contracts.Common;
using ThreeKnightStorage.Contracts.Manager;
using ThreeKnightStorage.Contracts.Operations;
using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Controllers;

/// <summary>
/// Dedicated controller for Role 4: Business Operations Manager (+ scoped Facility Manager rate read & rate-change proposal actions).
/// Manages system-wide facilities, general rental policies, direct facility rates, rate-change approvals, extra/overdue/transfer/cleaning fees,
/// discounts/fee-waiver promotions, system KPI monitoring, and system-wide reports + CSV export.
/// Strictly separated from System Administrator (Role 5) and branch-level Facility Manager operational endpoints.
/// </summary>
[ApiController]
[Route("api/operations")]
[Route("api/v1/operations")]
[Authorize]
public sealed class OperationsController(
    IBusinessOperationsService operationsService,
    IAdminManagementService adminFacilityService,
    IFacilityManagerService managerService) : ControllerBase
{
    // ==========================================
    // 1. System-Wide Facilities Management (Business Operations Manager ONLY)
    // ==========================================

    [Authorize(Roles = RoleConstants.OperationsOnly)]
    [HttpGet("facilities")]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<AdminFacilitySummaryDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetFacilities(
        [FromQuery] AdminFacilityQueryParameters query,
        CancellationToken cancellationToken)
    {
        var result = await adminFacilityService.GetFacilitiesAsync(query, cancellationToken);
        return Ok(ApiResponse<PagedResult<AdminFacilitySummaryDto>>.Ok(result, "Retrieved system facilities successfully."));
    }

    [Authorize(Roles = RoleConstants.OperationsOnly)]
    [HttpGet("facilities/{id:long}")]
    [ProducesResponseType(typeof(ApiResponse<AdminFacilityDetailDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetFacilityDetail(
        [FromRoute] long id,
        CancellationToken cancellationToken)
    {
        var result = await adminFacilityService.GetFacilityDetailAsync(id, cancellationToken);
        return Ok(ApiResponse<AdminFacilityDetailDto>.Ok(result, "Retrieved facility detail successfully."));
    }

    [Authorize(Roles = RoleConstants.OperationsOnly)]
    [HttpPost("facilities")]
    [ProducesResponseType(typeof(ApiResponse<AdminFacilityDetailDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CreateFacility(
        [FromBody] AdminCreateFacilityRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var actorUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify operator identity from token."));

        var result = await adminFacilityService.CreateFacilityAsync(request, actorUserId, cancellationToken);
        return Ok(ApiResponse<AdminFacilityDetailDto>.Ok(result, "Facility created successfully."));
    }

    [Authorize(Roles = RoleConstants.OperationsOnly)]
    [HttpPut("facilities/{id:long}")]
    [ProducesResponseType(typeof(ApiResponse<AdminFacilityDetailDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateFacility(
        [FromRoute] long id,
        [FromBody] AdminUpdateFacilityRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var actorUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify operator identity from token."));

        var result = await adminFacilityService.UpdateFacilityAsync(id, request, actorUserId, cancellationToken);
        return Ok(ApiResponse<AdminFacilityDetailDto>.Ok(result, "Facility updated successfully."));
    }

    [Authorize(Roles = RoleConstants.OperationsOnly)]
    [HttpPut("facilities/{id:long}/status")]
    [ProducesResponseType(typeof(ApiResponse<AdminFacilityDetailDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateFacilityStatus(
        [FromRoute] long id,
        [FromBody] AdminUpdateFacilityStatusRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var actorUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify operator identity from token."));

        var result = await adminFacilityService.UpdateFacilityStatusAsync(id, request, actorUserId, cancellationToken);
        return Ok(ApiResponse<AdminFacilityDetailDto>.Ok(result, "Facility status updated successfully."));
    }

    // ==========================================
    // 2. General Rental Policies (deposit, renewal, cancellation, unit return, overdue, fee-waiver)
    // ==========================================

    [Authorize(Roles = RoleConstants.OperationsOrFacilityManager)]
    [HttpGet("policies")]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<OperationsPolicyDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPolicies(
        [FromQuery] OperationsPolicyQueryParameters query,
        CancellationToken cancellationToken)
    {
        var result = await operationsService.GetPoliciesAsync(query, cancellationToken);
        return Ok(ApiResponse<PagedResult<OperationsPolicyDto>>.Ok(result, "Retrieved rental policies successfully."));
    }

    [Authorize(Roles = RoleConstants.OperationsOnly)]
    [HttpPost("policies")]
    [ProducesResponseType(typeof(ApiResponse<OperationsPolicyDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CreatePolicy(
        [FromBody] OperationsCreatePolicyRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var actorUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify operator identity from token."));

        var result = await operationsService.CreatePolicyAsync(request, actorUserId, cancellationToken);
        return Ok(ApiResponse<OperationsPolicyDto>.Ok(result, "Policy version published successfully."));
    }

    [Authorize(Roles = RoleConstants.OperationsOrFacilityManager)]
    [HttpGet("policies/transfer-limits")]
    [ProducesResponseType(typeof(ApiResponse<OperationsTransferLimitsOverviewDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetTransferLimits(
        [FromQuery] DateOnly? effectiveOn,
        CancellationToken cancellationToken)
    {
        var result = await operationsService.GetTransferLimitsAsync(effectiveOn, cancellationToken);
        return Ok(ApiResponse<OperationsTransferLimitsOverviewDto>.Ok(result, "Retrieved transfer limits policy successfully."));
    }

    [Authorize(Roles = RoleConstants.OperationsOnly)]
    [HttpPut("policies/transfer-limits")]
    [ProducesResponseType(typeof(ApiResponse<OperationsTransferLimitsOverviewDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> UpsertTransferLimits(
        [FromBody] OperationsUpsertTransferLimitsRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var actorUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify operator identity from token."));

        var result = await operationsService.UpsertTransferLimitsAsync(request, actorUserId, cancellationToken);
        return Ok(ApiResponse<OperationsTransferLimitsOverviewDto>.Ok(result, "Transfer limits policy updated successfully."));
    }

    // ==========================================
    // 3. Facility Rates (Direct CRUD by Business Operations Manager ONLY)
    //    & Rate Change Approval Workflow (Facility Manager proposes -> Operations approves/rejects)
    // ==========================================

    [Authorize(Roles = RoleConstants.OperationsOrFacilityManager)]
    [HttpGet("pricing/rates")]
    [HttpGet("/api/manager/facilities/{facilityId:long}/pricing/rates")]
    [HttpGet("/api/manager/pricing/rates")]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<OperationsRateDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetRates(
        [FromRoute] long? facilityId,
        [FromQuery] OperationsRateQueryParameters query,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var actorUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var targetFacilityId = facilityId ?? query.FacilityId;
        if (targetFacilityId.HasValue)
        {
            await managerService.ValidateFacilityAccessAsync(targetFacilityId.Value, actorUserId, IsBusinessOperationsManager(), cancellationToken);
            query.FacilityId = targetFacilityId.Value;
        }

        var result = await operationsService.GetRatesAsync(query, cancellationToken);
        return Ok(ApiResponse<PagedResult<OperationsRateDto>>.Ok(result, "Retrieved facility rates successfully."));
    }

    [Authorize(Roles = RoleConstants.OperationsOnly)]
    [HttpPut("pricing/rates")]
    [HttpPut("/api/manager/facilities/{facilityId:long}/pricing/rates")]
    [HttpPut("/api/manager/pricing/rates")]
    [ProducesResponseType(typeof(ApiResponse<OperationsRateDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpsertRate(
        [FromRoute] long? facilityId,
        [FromBody] OperationsUpsertRateRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var actorUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify operator identity from token."));

        if (facilityId.HasValue)
            request.FacilityId = facilityId.Value;

        var result = await operationsService.UpsertRateAsync(request, actorUserId, cancellationToken);
        return Ok(ApiResponse<OperationsRateDto>.Ok(result, "Facility rate saved successfully."));
    }

    [Authorize(Roles = RoleConstants.OperationsOnly)]
    [HttpPost("pricing/rates/bulk-sync")]
    [HttpPost("/api/manager/facilities/{facilityId:long}/pricing/rates/bulk-sync")]
    [HttpPost("/api/manager/pricing/rates/bulk-sync")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<OperationsRateDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> BulkUpsertRates(
        [FromRoute] long? facilityId,
        [FromBody] BulkUpsertRatesRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var actorUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify operator identity from token."));

        if (facilityId.HasValue && facilityId.Value > 0)
            request.FacilityId = facilityId.Value;

        var result = await operationsService.BulkUpsertRatesAsync(request, actorUserId, cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<OperationsRateDto>>.Ok(result, "Bulk facility rates synchronized successfully."));
    }

    [Authorize(Roles = RoleConstants.OperationsOrFacilityManager)]
    [HttpGet("pricing/rate-change-requests")]
    [HttpGet("/api/manager/facilities/{facilityId:long}/pricing/rate-change-requests")]
    [HttpGet("/api/manager/pricing/rate-change-requests")]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<OperationsRateChangeRequestDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetRateChangeRequests(
        [FromRoute] long? facilityId,
        [FromQuery] OperationsRateChangeRequestQueryParameters query,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var actorUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var isOps = IsBusinessOperationsManager();
        var targetFacilityId = facilityId ?? query.FacilityId;
        if (targetFacilityId.HasValue)
        {
            await managerService.ValidateFacilityAccessAsync(targetFacilityId.Value, actorUserId, isOps, cancellationToken);
            query.FacilityId = targetFacilityId.Value;
        }

        var result = await operationsService.GetRateChangeRequestsAsync(
            query,
            scopedManagerUserId: isOps ? null : actorUserId,
            cancellationToken);
        return Ok(ApiResponse<PagedResult<OperationsRateChangeRequestDto>>.Ok(result, "Retrieved rate change requests successfully."));
    }

    [Authorize(Roles = RoleConstants.OperationsOrFacilityManager)]
    [HttpPost("pricing/rate-change-requests")]
    [HttpPost("/api/manager/facilities/{facilityId:long}/pricing/rate-change-requests")]
    [HttpPost("/api/manager/pricing/rate-change-requests")]
    [ProducesResponseType(typeof(ApiResponse<OperationsRateChangeRequestDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CreateRateChangeRequest(
        [FromRoute] long? facilityId,
        [FromBody] CreateRateChangeRequestDto request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var actorUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        if (facilityId.HasValue)
            request.FacilityId = facilityId.Value;

        await managerService.ValidateFacilityAccessAsync(request.FacilityId, actorUserId, IsBusinessOperationsManager(), cancellationToken);

        var result = await operationsService.CreateRateChangeRequestAsync(request, actorUserId, cancellationToken);
        return Ok(ApiResponse<OperationsRateChangeRequestDto>.Ok(result, "Đã gửi đề xuất thay đổi biểu giá chờ Quản lý vận hành phê duyệt."));
    }

    [Authorize(Roles = RoleConstants.OperationsOnly)]
    [HttpPost("pricing/rate-change-requests/{id:long}/approve")]
    [ProducesResponseType(typeof(ApiResponse<OperationsRateChangeRequestDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ApproveRateChangeRequest(
        [FromRoute] long id,
        [FromBody] ApproveRateChangeRequestDto? request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var actorUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify operator identity from token."));

        var result = await operationsService.ApproveRateChangeRequestAsync(id, request, actorUserId, cancellationToken);
        return Ok(ApiResponse<OperationsRateChangeRequestDto>.Ok(result, "Đã phê duyệt và áp dụng biểu giá mới thành công."));
    }

    [Authorize(Roles = RoleConstants.OperationsOnly)]
    [HttpPost("pricing/rate-change-requests/{id:long}/reject")]
    [ProducesResponseType(typeof(ApiResponse<OperationsRateChangeRequestDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RejectRateChangeRequest(
        [FromRoute] long id,
        [FromBody] RejectRateChangeRequestDto request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var actorUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify operator identity from token."));

        var result = await operationsService.RejectRateChangeRequestAsync(id, request, actorUserId, cancellationToken);
        return Ok(ApiResponse<OperationsRateChangeRequestDto>.Ok(result, "Đã từ chối đề xuất thay đổi biểu giá."));
    }

    [Authorize(Roles = RoleConstants.OperationsOrFacilityManager)]
    [HttpPost("pricing/rate-change-requests/{id:long}/cancel")]
    [HttpPost("/api/manager/pricing/rate-change-requests/{id:long}/cancel")]
    [ProducesResponseType(typeof(ApiResponse<OperationsRateChangeRequestDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CancelRateChangeRequest(
        [FromRoute] long id,
        [FromBody] CancelRateChangeRequestDto? request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var actorUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await operationsService.CancelRateChangeRequestAsync(
            id, request, actorUserId, IsBusinessOperationsManager(), cancellationToken);
        return Ok(ApiResponse<OperationsRateChangeRequestDto>.Ok(result, "Đã hủy đề xuất thay đổi biểu giá."));
    }

    // ==========================================
    // 4. Extra Fees, Overdue Fees, Transfer Processing Fee & Cleaning Fees
    // ==========================================

    [Authorize(Roles = RoleConstants.OperationsOrFacilityManager)]
    [HttpGet("pricing/fees")]
    [HttpGet("/api/manager/pricing/fees")]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<OperationsFeeDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetFees(
        [FromQuery] OperationsFeeQueryParameters query,
        CancellationToken cancellationToken)
    {
        var result = await operationsService.GetFeesAsync(query, cancellationToken);
        return Ok(ApiResponse<PagedResult<OperationsFeeDto>>.Ok(result, "Retrieved fee rules successfully."));
    }

    [Authorize(Roles = RoleConstants.OperationsOnly)]
    [HttpPut("pricing/fees")]
    [HttpPut("/api/manager/pricing/fees")]
    [ProducesResponseType(typeof(ApiResponse<OperationsFeeDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpsertFee(
        [FromBody] OperationsUpsertFeeRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var actorUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify operator identity from token."));

        var result = await operationsService.UpsertFeeAsync(request, actorUserId, cancellationToken);
        return Ok(ApiResponse<OperationsFeeDto>.Ok(result, "Fee rule saved successfully."));
    }

    [Authorize(Roles = RoleConstants.OperationsOnly)]
    [HttpGet("pricing/transfer-fees")]
    [ProducesResponseType(typeof(ApiResponse<AdminTransferFeeOverviewDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetTransferFeeOverview(
        [FromQuery] DateOnly? effectiveOn,
        CancellationToken cancellationToken)
    {
        var result = await operationsService.GetTransferFeeOverviewAsync(effectiveOn, cancellationToken);
        return Ok(ApiResponse<AdminTransferFeeOverviewDto>.Ok(result, "Retrieved transfer fee configuration successfully."));
    }

    [Authorize(Roles = RoleConstants.OperationsOnly)]
    [HttpPut("pricing/transfer-processing-fee")]
    [ProducesResponseType(typeof(ApiResponse<OperationsFeeDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpsertTransferProcessingFee(
        [FromBody] AdminUpsertTransferProcessingFeeRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var actorUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify operator identity from token."));

        var result = await operationsService.UpsertTransferProcessingFeeAsync(request, actorUserId, cancellationToken);
        return Ok(ApiResponse<OperationsFeeDto>.Ok(result, "Transfer processing fee saved successfully."));
    }

    [Authorize(Roles = RoleConstants.OperationsOnly)]
    [HttpPut("pricing/cleaning-fees")]
    [ProducesResponseType(typeof(ApiResponse<OperationsFeeDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpsertOldUnitCleaningFee(
        [FromBody] AdminUpsertOldUnitCleaningFeeRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var actorUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify operator identity from token."));

        var result = await operationsService.UpsertOldUnitCleaningFeeAsync(request, actorUserId, cancellationToken);
        return Ok(ApiResponse<OperationsFeeDto>.Ok(result, "Old-unit cleaning fee saved successfully."));
    }

    // ==========================================
    // 5. Promotions & Discounts
    // ==========================================

    [Authorize(Roles = RoleConstants.OperationsOrFacilityManager)]
    [HttpGet("promotions")]
    [HttpGet("/api/manager/promotions")]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<OperationsPromotionDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPromotions(
        [FromQuery] OperationsPromotionQueryParameters query,
        CancellationToken cancellationToken)
    {
        var result = await operationsService.GetPromotionsAsync(query, cancellationToken);
        return Ok(ApiResponse<PagedResult<OperationsPromotionDto>>.Ok(result, "Retrieved promotions successfully."));
    }

    [Authorize(Roles = RoleConstants.OperationsOnly)]
    [HttpPost("promotions")]
    [HttpPost("/api/manager/promotions")]
    [ProducesResponseType(typeof(ApiResponse<OperationsPromotionDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CreatePromotion(
        [FromBody] OperationsCreatePromotionRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var actorUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify operator identity from token."));

        var result = await operationsService.CreatePromotionAsync(request, actorUserId, cancellationToken);
        return Ok(ApiResponse<OperationsPromotionDto>.Ok(result, "Promotion created successfully."));
    }

    [Authorize(Roles = RoleConstants.OperationsOnly)]
    [HttpPut("promotions/{id:long}/status")]
    [HttpPut("/api/manager/promotions/{id:long}/status")]
    [ProducesResponseType(typeof(ApiResponse<OperationsPromotionDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdatePromotionStatus(
        [FromRoute] long id,
        [FromBody] OperationsUpdatePromotionStatusRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var actorUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify operator identity from token."));

        var result = await operationsService.UpdatePromotionStatusAsync(id, request, actorUserId, cancellationToken);
        return Ok(ApiResponse<OperationsPromotionDto>.Ok(result, "Promotion status updated successfully."));
    }

    // ==========================================
    // 6. System-Wide Monitoring Dashboard & Reports (+ CSV Export)
    // ==========================================

    [Authorize(Roles = RoleConstants.OperationsOnly)]
    [HttpGet("dashboard/overview")]
    [ProducesResponseType(typeof(ApiResponse<AdminDashboardOverviewDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetDashboardOverview(CancellationToken cancellationToken)
    {
        var result = await adminFacilityService.GetDashboardOverviewAsync(cancellationToken);
        return Ok(ApiResponse<AdminDashboardOverviewDto>.Ok(result, "Retrieved system-wide operations KPIs successfully."));
    }

    [Authorize(Roles = RoleConstants.OperationsOnly)]
    [HttpGet("reports/system")]
    [ProducesResponseType(typeof(ApiResponse<OperationsSystemReportDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetSystemReport(
        [FromQuery] OperationsSystemReportQueryParameters query,
        CancellationToken cancellationToken)
    {
        var result = await operationsService.GetSystemReportAsync(query, cancellationToken);
        return Ok(ApiResponse<OperationsSystemReportDto>.Ok(result, "Retrieved system-wide report successfully."));
    }

    [Authorize(Roles = RoleConstants.OperationsOnly)]
    [HttpGet("reports/system/export")]
    public async Task<IActionResult> ExportSystemReportCsv(
        [FromQuery] OperationsSystemReportQueryParameters query,
        CancellationToken cancellationToken)
    {
        var export = await operationsService.ExportSystemReportCsvAsync(query, cancellationToken);
        return File(export.Content, export.ContentType, export.FileName);
    }

    // ==========================================
    // 7. Peak Access Hours Analytics & Shared Shift Scheduling (Operations + Scoped Facility Manager)
    // ==========================================

    [Authorize(Roles = RoleConstants.OperationsOrFacilityManager)]
    [HttpGet("analytics/peak-access-hours")]
    [HttpGet("/api/manager/analytics/peak-access-hours")]
    [ProducesResponseType(typeof(ApiResponse<PeakAccessHoursResponseDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetPeakAccessHours(
        [FromQuery] PeakAccessHoursQueryParameters query,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var actorUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await managerService.GetPeakAccessHoursAsync(
            query, actorUserId, IsBusinessOperationsManager(), cancellationToken);
        return Ok(ApiResponse<PeakAccessHoursResponseDto>.Ok(result, "Retrieved peak access hours analytics successfully."));
    }

    [Authorize(Roles = RoleConstants.OperationsOrFacilityManager)]
    [HttpGet("facilities/{facilityId:long}/shifts")]
    [HttpGet("/api/manager/facilities/{facilityId:long}/shifts")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ManagerStaffShiftDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetShifts(
        [FromRoute] long facilityId,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var actorUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await managerService.GetShiftsAsync(
            facilityId, actorUserId, IsBusinessOperationsManager(), cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<ManagerStaffShiftDto>>.Ok(result, "Retrieved shifts successfully."));
    }

    [Authorize(Roles = RoleConstants.OperationsOrFacilityManager)]
    [HttpPost("facilities/{facilityId:long}/shifts")]
    [HttpPost("/api/manager/facilities/{facilityId:long}/shifts")]
    [ProducesResponseType(typeof(ApiResponse<ManagerStaffShiftDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CreateShift(
        [FromRoute] long facilityId,
        [FromBody] ManagerCreateShiftRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var actorUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await managerService.CreateShiftAsync(
            facilityId, request, actorUserId, IsBusinessOperationsManager(), cancellationToken);
        return Ok(ApiResponse<ManagerStaffShiftDto>.Ok(result, "Staff shift created successfully."));
    }

    [Authorize(Roles = RoleConstants.OperationsOrFacilityManager)]
    [HttpGet("facilities/{facilityId:long}/shift-roster")]
    [HttpGet("/api/manager/facilities/{facilityId:long}/shift-roster")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ManagerShiftRosterItemDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetShiftRoster(
        [FromRoute] long facilityId,
        [FromQuery] DateTimeOffset? fromDate,
        [FromQuery] DateTimeOffset? toDate,
        [FromQuery] long? employeeId,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var actorUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await managerService.GetShiftRosterAsync(
            facilityId, fromDate, toDate, employeeId, actorUserId, IsBusinessOperationsManager(), cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<ManagerShiftRosterItemDto>>.Ok(result, "Retrieved shift roster successfully."));
    }

    [Authorize(Roles = RoleConstants.OperationsOrFacilityManager)]
    [HttpPost("facilities/{facilityId:long}/shift-assignments")]
    [HttpPost("/api/manager/facilities/{facilityId:long}/shift-assignments")]
    [ProducesResponseType(typeof(ApiResponse<ManagerShiftAssignmentDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> AssignShift(
        [FromRoute] long facilityId,
        [FromBody] ManagerCreateShiftAssignmentRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var actorUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await managerService.AssignShiftAsync(
            facilityId, request, actorUserId, IsBusinessOperationsManager(), cancellationToken);
        return Ok(ApiResponse<ManagerShiftAssignmentDto>.Ok(result, "Shift assignment completed successfully."));
    }

    [Authorize(Roles = RoleConstants.OperationsOrFacilityManager)]
    [HttpDelete("facilities/{facilityId:long}/shift-assignments/{shiftId:long}/{employeeId:long}")]
    [HttpDelete("/api/manager/facilities/{facilityId:long}/shift-assignments/{shiftId:long}/{employeeId:long}")]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> DeleteShiftAssignment(
        [FromRoute] long facilityId,
        [FromRoute] long shiftId,
        [FromRoute] long employeeId,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var actorUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        await managerService.DeleteShiftAssignmentAsync(
            facilityId, shiftId, employeeId, actorUserId, IsBusinessOperationsManager(), cancellationToken);
        return Ok(ApiResponse.Ok("Shift assignment removed successfully."));
    }

    [Authorize(Roles = RoleConstants.OperationsOrFacilityManager)]
    [HttpPost("facilities/{facilityId:long}/shift-assignments/batch-save")]
    [HttpPost("/api/manager/facilities/{facilityId:long}/shift-assignments/batch-save")]
    [ProducesResponseType(typeof(ApiResponse<ManagerBatchSaveShiftAssignmentsResultDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> BatchSaveShiftAssignments(
        [FromRoute] long facilityId,
        [FromBody] ManagerBatchSaveShiftAssignmentsRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var actorUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await managerService.BatchSaveShiftAssignmentsAsync(
            facilityId, request, actorUserId, IsBusinessOperationsManager(), cancellationToken);
        return Ok(ApiResponse<ManagerBatchSaveShiftAssignmentsResultDto>.Ok(result, "Batch shift assignments saved successfully."));
    }

    [Authorize(Roles = RoleConstants.OperationsOrFacilityManager)]
    [HttpGet("facilities/{facilityId:long}/staff")]
    [HttpGet("/api/manager/facilities/{facilityId:long}/staff")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ManagerFacilityStaffDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetFacilityStaff(
        [FromRoute] long facilityId,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var actorUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await managerService.GetFacilityStaffAsync(
            facilityId, actorUserId, IsBusinessOperationsManager(), cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<ManagerFacilityStaffDto>>.Ok(result, "Retrieved facility staff successfully."));
    }

    private bool TryGetUserId(out long userId)
    {
        userId = 0;
        var claim = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        return !string.IsNullOrEmpty(claim) && long.TryParse(claim, out userId);
    }

    private bool IsBusinessOperationsManager() =>
        User.IsInRole(RoleConstants.BusinessOperationsManager) ||
        User.IsInRole(RoleConstants.BusinessOperationsManagerClaimAlias);
}
