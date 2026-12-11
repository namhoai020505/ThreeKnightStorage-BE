using ThreeKnightStorage.Contracts.Common;
using ThreeKnightStorage.Contracts.Compensation;

namespace ThreeKnightStorage.Application.Interfaces;

/// <summary>
/// Standalone Compensation Claim service (Group 3) covering intake, field incident report,
/// evidence attachment, manual cause/amount assessment (Facility Manager), explicit customer
/// offset consent, independent final financial approval &amp; payout recording
/// (Business Operations Manager — Option A for G3-AUTH-01), withdrawal, and read-only audit queries.
/// </summary>
public interface ICompensationClaimService
{
    // Customer operations (strict ownership)
    Task<CompensationClaimDetailDto> CreateClaimAsync(
        long customerId,
        CreateCompensationClaimRequest request,
        CancellationToken cancellationToken = default);

    Task<PagedResult<CompensationClaimSummaryDto>> GetCustomerClaimsAsync(
        long customerId,
        CompensationClaimQueryParameters query,
        CancellationToken cancellationToken = default);

    Task<CompensationClaimDetailDto> GetCustomerClaimDetailAsync(
        long customerId,
        long claimId,
        CancellationToken cancellationToken = default);

    Task<CompensationClaimEvidenceDto> AddCustomerEvidenceAsync(
        long customerId,
        long claimId,
        AddCompensationClaimEvidenceRequest request,
        CancellationToken cancellationToken = default);

    Task<CompensationClaimDetailDto> RespondOffsetConsentAsync(
        long customerId,
        long claimId,
        RespondCompensationOffsetConsentRequest request,
        CancellationToken cancellationToken = default);

    Task<CompensationClaimDetailDto> WithdrawClaimAsync(
        long customerId,
        long claimId,
        WithdrawCompensationClaimRequest request,
        CancellationToken cancellationToken = default);

    // Staff operations (facility-scoped intake support, field incident report & evidence)
    Task<PagedResult<CompensationClaimSummaryDto>> GetStaffFacilityClaimsAsync(
        long employeeUserId,
        CompensationClaimQueryParameters query,
        CancellationToken cancellationToken = default);

    Task<CompensationClaimDetailDto> GetStaffClaimDetailAsync(
        long employeeUserId,
        long claimId,
        CancellationToken cancellationToken = default);

    Task<CompensationClaimDetailDto> RecordIncidentReportAsync(
        long employeeUserId,
        long claimId,
        RecordStaffIncidentReportRequest request,
        string actorRole,
        CancellationToken cancellationToken = default);

    Task<CompensationClaimEvidenceDto> AddStaffEvidenceAsync(
        long employeeUserId,
        long claimId,
        AddCompensationClaimEvidenceRequest request,
        string actorRole,
        CancellationToken cancellationToken = default);

    // Facility Manager operations (facility-scoped verification & manual assessment — no final approval/payout)
    Task<PagedResult<CompensationClaimSummaryDto>> GetManagerFacilityClaimsAsync(
        long managerUserId,
        long facilityId,
        CompensationClaimQueryParameters query,
        CancellationToken cancellationToken = default);

    Task<CompensationClaimDetailDto> GetManagerClaimDetailAsync(
        long managerUserId,
        long claimId,
        CancellationToken cancellationToken = default);

    Task<CompensationClaimEvidenceDto> AddManagerEvidenceAsync(
        long managerUserId,
        long claimId,
        AddCompensationClaimEvidenceRequest request,
        CancellationToken cancellationToken = default);

    Task<CompensationClaimDetailDto> AssessClaimAsync(
        long managerUserId,
        long claimId,
        AssessCompensationClaimRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CompensationClaimAuditEntryDto>> GetManagerClaimAuditAsync(
        long managerUserId,
        long claimId,
        CancellationToken cancellationToken = default);

    // Independent final financial approval & payout (Business Operations Manager — Option A)
    Task<CompensationClaimDetailDto> DecideFinalClaimAsync(
        long operationsUserId,
        long claimId,
        FinalDecideCompensationClaimRequest request,
        CancellationToken cancellationToken = default);

    Task<CompensationClaimDetailDto> RecordPayoutAsync(
        long operationsUserId,
        long claimId,
        RecordCompensationPayoutRequest request,
        CancellationToken cancellationToken = default);

    // Global read-only audit queries (System Administrator / Business Operations Manager)
    Task<PagedResult<CompensationClaimSummaryDto>> GetGlobalClaimsAuditAsync(
        CompensationClaimQueryParameters query,
        CancellationToken cancellationToken = default);

    Task<CompensationClaimDetailDto> GetGlobalClaimDetailAuditAsync(
        long claimId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CompensationClaimAuditEntryDto>> GetGlobalClaimAuditTrailAsync(
        long claimId,
        CancellationToken cancellationToken = default);
}
