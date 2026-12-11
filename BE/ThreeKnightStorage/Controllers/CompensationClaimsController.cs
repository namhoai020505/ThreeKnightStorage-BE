using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Contracts.Common;
using ThreeKnightStorage.Contracts.Compensation;
using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Controllers;

/// <summary>
/// Standalone Compensation Claim endpoints (Group 3) — strictly separate from refunds and ticket charge proposals.
/// Workflow enforces Separation of Duties (Option A resolved for G3-AUTH-01):
/// Customer intake &amp; offset consent -> Staff field incident report &amp; evidence ->
/// Facility Manager cause verification &amp; manual assessment ->
/// Business Operations Manager independent final financial approval &amp; payout recording.
/// System Administrator holds read-only audit visibility.
/// </summary>
[ApiController]
[Authorize]
public sealed class CompensationClaimsController(ICompensationClaimService claimService) : ControllerBase
{
    // ==========================================
    // 1. Customer Intake, Evidence, Offset Consent & Withdrawal
    // ==========================================

    [Authorize(Roles = RoleConstants.Customer)]
    [HttpPost("/api/customer/compensation-claims")]
    [HttpPost("/api/v1/compensation-claims")]
    [ProducesResponseType(typeof(ApiResponse<CompensationClaimDetailDto>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> CreateCustomerClaim(
        [FromBody] CreateCompensationClaimRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var customerId))
            return Unauthorized(ApiResponse.Fail("Cannot identify customer identity from token."));

        var created = await claimService.CreateClaimAsync(customerId, request, cancellationToken);
        return StatusCode(
            StatusCodes.Status201Created,
            ApiResponse<CompensationClaimDetailDto>.Ok(created, "Compensation claim submitted successfully."));
    }

    [Authorize(Roles = RoleConstants.Customer)]
    [HttpGet("/api/customer/compensation-claims")]
    [HttpGet("/api/v1/compensation-claims")]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<CompensationClaimSummaryDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetCustomerClaims(
        [FromQuery] CompensationClaimQueryParameters query,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var customerId))
            return Unauthorized(ApiResponse.Fail("Cannot identify customer identity from token."));

        var result = await claimService.GetCustomerClaimsAsync(customerId, query, cancellationToken);
        return Ok(ApiResponse<PagedResult<CompensationClaimSummaryDto>>.Ok(result, "Retrieved compensation claims successfully."));
    }

    [Authorize(Roles = RoleConstants.Customer)]
    [HttpGet("/api/customer/compensation-claims/{id:long}")]
    [HttpGet("/api/v1/compensation-claims/{id:long}")]
    [ProducesResponseType(typeof(ApiResponse<CompensationClaimDetailDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetCustomerClaimDetail(
        [FromRoute] long id,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var customerId))
            return Unauthorized(ApiResponse.Fail("Cannot identify customer identity from token."));

        var result = await claimService.GetCustomerClaimDetailAsync(customerId, id, cancellationToken);
        return Ok(ApiResponse<CompensationClaimDetailDto>.Ok(result, "Retrieved compensation claim detail successfully."));
    }

    [Authorize(Roles = RoleConstants.Customer)]
    [HttpPost("/api/customer/compensation-claims/{id:long}/evidences")]
    [HttpPost("/api/v1/compensation-claims/{id:long}/evidences")]
    [ProducesResponseType(typeof(ApiResponse<CompensationClaimEvidenceDto>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> AddCustomerEvidence(
        [FromRoute] long id,
        [FromBody] AddCompensationClaimEvidenceRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var customerId))
            return Unauthorized(ApiResponse.Fail("Cannot identify customer identity from token."));

        var result = await claimService.AddCustomerEvidenceAsync(customerId, id, request, cancellationToken);
        return StatusCode(
            StatusCodes.Status201Created,
            ApiResponse<CompensationClaimEvidenceDto>.Ok(result, "Evidence attached to compensation claim successfully."));
    }

    [Authorize(Roles = RoleConstants.Customer)]
    [HttpPost("/api/customer/compensation-claims/{id:long}/offset-consent")]
    [HttpPost("/api/v1/compensation-claims/{id:long}/offset-consent")]
    [ProducesResponseType(typeof(ApiResponse<CompensationClaimDetailDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> RespondOffsetConsent(
        [FromRoute] long id,
        [FromBody] RespondCompensationOffsetConsentRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var customerId))
            return Unauthorized(ApiResponse.Fail("Cannot identify customer identity from token."));

        var result = await claimService.RespondOffsetConsentAsync(customerId, id, request, cancellationToken);
        return Ok(ApiResponse<CompensationClaimDetailDto>.Ok(result, "Offset consent response recorded successfully."));
    }

    [Authorize(Roles = RoleConstants.Customer)]
    [HttpPost("/api/customer/compensation-claims/{id:long}/withdraw")]
    [HttpPost("/api/v1/compensation-claims/{id:long}/withdraw")]
    [ProducesResponseType(typeof(ApiResponse<CompensationClaimDetailDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> WithdrawCustomerClaim(
        [FromRoute] long id,
        [FromBody] WithdrawCompensationClaimRequest? request,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var customerId))
            return Unauthorized(ApiResponse.Fail("Cannot identify customer identity from token."));

        var result = await claimService.WithdrawClaimAsync(customerId, id, request ?? new WithdrawCompensationClaimRequest(), cancellationToken);
        return Ok(ApiResponse<CompensationClaimDetailDto>.Ok(result, "Compensation claim withdrawn successfully."));
    }

    // ==========================================
    // 2. Staff Field Incident Report & Evidence (Facility-Scoped)
    // ==========================================

    [Authorize(Roles = RoleConstants.StaffOrManager)]
    [HttpGet("/api/staff/compensation-claims")]
    [HttpGet("/api/v1/staff/compensation-claims")]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<CompensationClaimSummaryDto>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetStaffClaims(
        [FromQuery] CompensationClaimQueryParameters query,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var employeeUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify employee identity from token."));

        var result = await claimService.GetStaffFacilityClaimsAsync(employeeUserId, query, cancellationToken);
        return Ok(ApiResponse<PagedResult<CompensationClaimSummaryDto>>.Ok(result, "Retrieved facility compensation claims successfully."));
    }

    [Authorize(Roles = RoleConstants.StaffOrManager)]
    [HttpGet("/api/staff/compensation-claims/{id:long}")]
    [HttpGet("/api/v1/staff/compensation-claims/{id:long}")]
    [ProducesResponseType(typeof(ApiResponse<CompensationClaimDetailDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetStaffClaimDetail(
        [FromRoute] long id,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var employeeUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify employee identity from token."));

        var result = await claimService.GetStaffClaimDetailAsync(employeeUserId, id, cancellationToken);
        return Ok(ApiResponse<CompensationClaimDetailDto>.Ok(result, "Retrieved compensation claim detail successfully."));
    }

    [Authorize(Roles = RoleConstants.StaffOrManager)]
    [HttpPost("/api/staff/compensation-claims/{id:long}/incident-report")]
    [HttpPost("/api/v1/staff/compensation-claims/{id:long}/incident-report")]
    [ProducesResponseType(typeof(ApiResponse<CompensationClaimDetailDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> RecordIncidentReport(
        [FromRoute] long id,
        [FromBody] RecordStaffIncidentReportRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var employeeUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify employee identity from token."));

        var result = await claimService.RecordIncidentReportAsync(
            employeeUserId, id, request, ResolveStaffOrManagerRole(), cancellationToken);
        return Ok(ApiResponse<CompensationClaimDetailDto>.Ok(result, "Field incident report recorded successfully."));
    }

    [Authorize(Roles = RoleConstants.StaffOrManager)]
    [HttpPost("/api/staff/compensation-claims/{id:long}/evidences")]
    [HttpPost("/api/v1/staff/compensation-claims/{id:long}/evidences")]
    [ProducesResponseType(typeof(ApiResponse<CompensationClaimEvidenceDto>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> AddStaffEvidence(
        [FromRoute] long id,
        [FromBody] AddCompensationClaimEvidenceRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var employeeUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify employee identity from token."));

        var result = await claimService.AddStaffEvidenceAsync(
            employeeUserId, id, request, ResolveStaffOrManagerRole(), cancellationToken);
        return StatusCode(
            StatusCodes.Status201Created,
            ApiResponse<CompensationClaimEvidenceDto>.Ok(result, "Staff evidence attached successfully."));
    }

    // ==========================================
    // 3. Facility Manager Verification & Manual Assessment (Facility-Scoped; No Final Approval/Payout)
    // ==========================================

    [Authorize(Roles = RoleConstants.FacilityManagerOnly)]
    [HttpGet("/api/manager/facilities/{facilityId:long}/compensation-claims")]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<CompensationClaimSummaryDto>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetManagerFacilityClaims(
        [FromRoute] long facilityId,
        [FromQuery] CompensationClaimQueryParameters query,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var managerUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify manager identity from token."));

        var result = await claimService.GetManagerFacilityClaimsAsync(managerUserId, facilityId, query, cancellationToken);
        return Ok(ApiResponse<PagedResult<CompensationClaimSummaryDto>>.Ok(result, "Retrieved facility compensation claims successfully."));
    }

    [Authorize(Roles = RoleConstants.FacilityManagerOnly)]
    [HttpGet("/api/manager/compensation-claims/{id:long}")]
    [ProducesResponseType(typeof(ApiResponse<CompensationClaimDetailDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetManagerClaimDetail(
        [FromRoute] long id,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var managerUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify manager identity from token."));

        var result = await claimService.GetManagerClaimDetailAsync(managerUserId, id, cancellationToken);
        return Ok(ApiResponse<CompensationClaimDetailDto>.Ok(result, "Retrieved compensation claim detail successfully."));
    }

    [Authorize(Roles = RoleConstants.FacilityManagerOnly)]
    [HttpGet("/api/manager/compensation-claims/{id:long}/audit")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<CompensationClaimAuditEntryDto>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetManagerClaimAudit(
        [FromRoute] long id,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var managerUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify manager identity from token."));

        var result = await claimService.GetManagerClaimAuditAsync(managerUserId, id, cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<CompensationClaimAuditEntryDto>>.Ok(result, "Retrieved compensation claim audit trail successfully."));
    }

    [Authorize(Roles = RoleConstants.FacilityManagerOnly)]
    [HttpPost("/api/manager/compensation-claims/{id:long}/evidences")]
    [ProducesResponseType(typeof(ApiResponse<CompensationClaimEvidenceDto>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> AddManagerEvidence(
        [FromRoute] long id,
        [FromBody] AddCompensationClaimEvidenceRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var managerUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify manager identity from token."));

        var result = await claimService.AddManagerEvidenceAsync(managerUserId, id, request, cancellationToken);
        return StatusCode(
            StatusCodes.Status201Created,
            ApiResponse<CompensationClaimEvidenceDto>.Ok(result, "Manager evidence attached successfully."));
    }

    [Authorize(Roles = RoleConstants.FacilityManagerOnly)]
    [HttpPut("/api/manager/compensation-claims/{id:long}/assessment")]
    [ProducesResponseType(typeof(ApiResponse<CompensationClaimDetailDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> AssessClaim(
        [FromRoute] long id,
        [FromBody] AssessCompensationClaimRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var managerUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify manager identity from token."));

        var result = await claimService.AssessClaimAsync(managerUserId, id, request, cancellationToken);
        return Ok(ApiResponse<CompensationClaimDetailDto>.Ok(result, "Compensation claim assessment saved successfully."));
    }

    // ==========================================
    // 4. Independent Final Approval & Payout (Business Operations Manager ONLY — Option A)
    // ==========================================

    [Authorize(Roles = RoleConstants.OperationsOnly)]
    [HttpPut("/api/operations/compensation-claims/{id:long}/final-decision")]
    [HttpPut("/api/v1/operations/compensation-claims/{id:long}/final-decision")]
    [ProducesResponseType(typeof(ApiResponse<CompensationClaimDetailDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> DecideFinalClaim(
        [FromRoute] long id,
        [FromBody] FinalDecideCompensationClaimRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var operationsUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify operator identity from token."));

        var result = await claimService.DecideFinalClaimAsync(operationsUserId, id, request, cancellationToken);
        return Ok(ApiResponse<CompensationClaimDetailDto>.Ok(result, "Final compensation claim decision recorded successfully."));
    }

    [Authorize(Roles = RoleConstants.OperationsOnly)]
    [HttpPost("/api/operations/compensation-claims/{id:long}/payout")]
    [HttpPost("/api/v1/operations/compensation-claims/{id:long}/payout")]
    [ProducesResponseType(typeof(ApiResponse<CompensationClaimDetailDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> RecordClaimPayout(
        [FromRoute] long id,
        [FromBody] RecordCompensationPayoutRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var operationsUserId))
            return Unauthorized(ApiResponse.Fail("Cannot identify operator identity from token."));

        var result = await claimService.RecordPayoutAsync(operationsUserId, id, request, cancellationToken);
        return Ok(ApiResponse<CompensationClaimDetailDto>.Ok(result, "Compensation claim payout recorded successfully."));
    }

    // ==========================================
    // 5. Read-Only Global Audit Queries (Admin & Operations)
    // ==========================================

    [Authorize(Roles = RoleConstants.AdminOnly)]
    [HttpGet("/api/admin/compensation-claims")]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<CompensationClaimSummaryDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAdminClaimsAudit(
        [FromQuery] CompensationClaimQueryParameters query,
        CancellationToken cancellationToken = default)
    {
        var result = await claimService.GetGlobalClaimsAuditAsync(query, cancellationToken);
        return Ok(ApiResponse<PagedResult<CompensationClaimSummaryDto>>.Ok(result, "Retrieved compensation claims for audit successfully."));
    }

    [Authorize(Roles = RoleConstants.AdminOnly)]
    [HttpGet("/api/admin/compensation-claims/{id:long}")]
    [ProducesResponseType(typeof(ApiResponse<CompensationClaimDetailDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetAdminClaimDetailAudit(
        [FromRoute] long id,
        CancellationToken cancellationToken = default)
    {
        var result = await claimService.GetGlobalClaimDetailAuditAsync(id, cancellationToken);
        return Ok(ApiResponse<CompensationClaimDetailDto>.Ok(result, "Retrieved compensation claim detail for audit successfully."));
    }

    [Authorize(Roles = RoleConstants.AdminOnly)]
    [HttpGet("/api/admin/compensation-claims/{id:long}/audit")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<CompensationClaimAuditEntryDto>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetAdminClaimAuditTrail(
        [FromRoute] long id,
        CancellationToken cancellationToken = default)
    {
        var result = await claimService.GetGlobalClaimAuditTrailAsync(id, cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<CompensationClaimAuditEntryDto>>.Ok(result, "Retrieved compensation claim audit trail successfully."));
    }

    [Authorize(Roles = RoleConstants.OperationsOnly)]
    [HttpGet("/api/operations/compensation-claims")]
    [HttpGet("/api/v1/operations/compensation-claims")]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<CompensationClaimSummaryDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetOperationsClaimsAudit(
        [FromQuery] CompensationClaimQueryParameters query,
        CancellationToken cancellationToken = default)
    {
        var result = await claimService.GetGlobalClaimsAuditAsync(query, cancellationToken);
        return Ok(ApiResponse<PagedResult<CompensationClaimSummaryDto>>.Ok(result, "Retrieved system-wide compensation claims successfully."));
    }

    [Authorize(Roles = RoleConstants.OperationsOnly)]
    [HttpGet("/api/operations/compensation-claims/{id:long}")]
    [HttpGet("/api/v1/operations/compensation-claims/{id:long}")]
    [ProducesResponseType(typeof(ApiResponse<CompensationClaimDetailDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetOperationsClaimDetailAudit(
        [FromRoute] long id,
        CancellationToken cancellationToken = default)
    {
        var result = await claimService.GetGlobalClaimDetailAuditAsync(id, cancellationToken);
        return Ok(ApiResponse<CompensationClaimDetailDto>.Ok(result, "Retrieved compensation claim detail successfully."));
    }

    [Authorize(Roles = RoleConstants.OperationsOnly)]
    [HttpGet("/api/operations/compensation-claims/{id:long}/audit")]
    [HttpGet("/api/v1/operations/compensation-claims/{id:long}/audit")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<CompensationClaimAuditEntryDto>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetOperationsClaimAuditTrail(
        [FromRoute] long id,
        CancellationToken cancellationToken = default)
    {
        var result = await claimService.GetGlobalClaimAuditTrailAsync(id, cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<CompensationClaimAuditEntryDto>>.Ok(result, "Retrieved compensation claim audit trail successfully."));
    }

    private bool TryGetUserId(out long userId)
    {
        userId = 0;
        var claim = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        return !string.IsNullOrEmpty(claim) && long.TryParse(claim, out userId);
    }

    private string ResolveStaffOrManagerRole() =>
        User.IsInRole(RoleConstants.FacilityManager) || User.IsInRole("Manager")
            ? RoleConstants.FacilityManager
            : RoleConstants.FacilityStaff;
}
