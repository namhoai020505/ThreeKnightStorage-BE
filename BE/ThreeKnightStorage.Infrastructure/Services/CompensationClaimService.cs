using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Contracts.Common;
using ThreeKnightStorage.Contracts.Compensation;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Persistence;

namespace ThreeKnightStorage.Infrastructure.Services;

public sealed class CompensationClaimService(ThreeKnightStorageDbContext dbContext) : ICompensationClaimService
{
    private static readonly JsonSerializerOptions AuditJsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    // ==========================================
    // 1. Customer Intake, Evidence, Offset Consent & Withdrawal
    // ==========================================

    public async Task<CompensationClaimDetailDto> CreateClaimAsync(
        long customerId,
        CreateCompensationClaimRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var title = NormalizeRequiredText(request.Title, CompensationClaimRulesConstants.MaxTitleLength, CompensationClaimErrors.InvalidTitle);
        var description = NormalizeRequiredText(request.IncidentDescription, CompensationClaimRulesConstants.MaxDescriptionLength, CompensationClaimErrors.InvalidDescription);
        var currency = NormalizeCurrency(request.Currency);

        if (request.RequestedAmount.HasValue && request.RequestedAmount.Value < 0m)
            throw AppException.FromError(CompensationClaimErrors.InvalidAmount);

        var agreement = await dbContext.RentalAgreements
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == request.AgreementId && a.CustomerId == customerId, cancellationToken)
            ?? throw AppException.FromError(CompensationClaimErrors.AgreementNotFound);

        if (request.TicketId.HasValue)
        {
            var ticket = await dbContext.SupportTickets
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == request.TicketId.Value && t.CustomerId == customerId, cancellationToken)
                ?? throw AppException.FromError(CompensationClaimErrors.TicketNotFound);

            if (ticket.FacilityId != agreement.FacilityId ||
                (ticket.AgreementId.HasValue && ticket.AgreementId.Value != agreement.Id))
            {
                throw AppException.FromError(CompensationClaimErrors.TicketAgreementMismatch);
            }
        }

        long? resolvedUnitId = request.StorageUnitId;
        if (resolvedUnitId.HasValue)
        {
            var unitValid = await dbContext.StorageUnits
                .AsNoTracking()
                .AnyAsync(u => u.Id == resolvedUnitId.Value && u.FacilityId == agreement.FacilityId, cancellationToken);
            if (!unitValid)
                throw AppException.FromError(CompensationClaimErrors.StorageUnitMismatch);
        }
        else
        {
            resolvedUnitId = await dbContext.UnitAllocations
                .AsNoTracking()
                .Where(ua => ua.AgreementId == agreement.Id)
                .OrderByDescending(ua => ua.Status == AllocationStatusConstants.Active)
                .ThenByDescending(ua => ua.Id)
                .Select(ua => (long?)ua.StorageUnitId)
                .FirstOrDefaultAsync(cancellationToken);
        }

        var agreementStoredItems = await dbContext.StoredItems
            .AsNoTracking()
            .Where(i => i.AgreementId == agreement.Id)
            .OrderBy(i => i.Id)
            .ToListAsync(cancellationToken);

        var storedItemLookup = agreementStoredItems.ToDictionary(i => i.Id);
        var now = DateTimeOffset.UtcNow;

        var claimItems = BuildClaimItems(request.Items, storedItemLookup, now);
        var claimEvidences = BuildEvidenceEntities(request.Evidences, customerId, RoleConstants.Customer, now);

        var snapshotJson = JsonSerializer.Serialize(
            agreementStoredItems.Select(i => new
            {
                i.Id,
                i.ItemName,
                i.Category,
                i.Quantity,
                i.EstimatedValue,
                i.RiskClassification,
                i.DeclarationSource,
                i.VerificationStatus,
                i.VerifiedBy,
                i.VerifiedAt,
                i.VerifiedInspectionId,
                i.DeclaredAt,
                i.UpdatedAt
            }),
            AuditJsonOptions);

        var claimNo = await GenerateUniqueClaimNoAsync(now, cancellationToken);

        // Save exact manual RequestedAmount (NULL if omitted). NEVER auto-compute from stored_items or item inputs,
        // NEVER apply caps/formulas/exemptions, and NEVER create rows in refunds or ticket_charge_proposals.
        var claim = new CompensationClaim
        {
            ClaimNo = claimNo,
            FacilityId = agreement.FacilityId,
            AgreementId = agreement.Id,
            CustomerId = customerId,
            TicketId = request.TicketId,
            StorageUnitId = resolvedUnitId,
            Title = title,
            IncidentDescription = description,
            IncidentOccurredAt = request.IncidentOccurredAt?.ToUniversalTime(),
            Status = CompensationClaimStatusConstants.Submitted,
            Currency = currency,
            RequestedAmount = request.RequestedAmount,
            AssessedAmount = null,
            OffsetProposedAmount = null,
            OffsetAmount = null,
            OffsetConsentStatus = CompensationOffsetConsentStatusConstants.None,
            CashPayoutAmount = null,
            StoredItemsSnapshotJson = snapshotJson,
            CreatedAt = now,
            UpdatedAt = now
        };

        foreach (var item in claimItems)
            claim.Items.Add(item);

        foreach (var ev in claimEvidences)
            claim.Evidences.Add(ev);

        dbContext.CompensationClaims.Add(claim);
        await dbContext.SaveChangesAsync(cancellationToken);

        dbContext.AuditLogs.Add(BuildAuditLog(
            claim,
            actorUserId: customerId,
            actorRole: RoleConstants.Customer,
            action: AuditActionConstants.Create,
            oldStateJson: null,
            newStateJson: SerializeClaimAuditState(claim, extra: new
            {
                itemCount = claim.Items.Count,
                unverifiedItemsCount = claim.Items.Count(i => i.VerificationStatusSnapshot == StoredItemVerificationStatusConstants.Unverified),
                evidenceCount = claim.Evidences.Count
            }),
            occurredAt: now));

        await dbContext.SaveChangesAsync(cancellationToken);

        return await LoadClaimDetailAsync(claim.Id, cancellationToken);
    }

    public async Task<PagedResult<CompensationClaimSummaryDto>> GetCustomerClaimsAsync(
        long customerId,
        CompensationClaimQueryParameters query,
        CancellationToken cancellationToken = default)
    {
        var baseQuery = dbContext.CompensationClaims
            .AsNoTracking()
            .Where(c => c.CustomerId == customerId);

        return await QueryClaimSummariesAsync(baseQuery, query, cancellationToken);
    }

    public async Task<CompensationClaimDetailDto> GetCustomerClaimDetailAsync(
        long customerId,
        long claimId,
        CancellationToken cancellationToken = default)
    {
        var owned = await dbContext.CompensationClaims
            .AsNoTracking()
            .AnyAsync(c => c.Id == claimId && c.CustomerId == customerId, cancellationToken);

        if (!owned)
            throw AppException.FromError(CompensationClaimErrors.NotFound);

        return await LoadClaimDetailAsync(claimId, cancellationToken);
    }

    public async Task<CompensationClaimEvidenceDto> AddCustomerEvidenceAsync(
        long customerId,
        long claimId,
        AddCompensationClaimEvidenceRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var claim = await dbContext.CompensationClaims
            .FirstOrDefaultAsync(c => c.Id == claimId && c.CustomerId == customerId, cancellationToken)
            ?? throw AppException.FromError(CompensationClaimErrors.NotFound);

        return await AppendEvidenceInternalAsync(claim, customerId, RoleConstants.Customer, request, cancellationToken);
    }

    public async Task<CompensationClaimDetailDto> RespondOffsetConsentAsync(
        long customerId,
        long claimId,
        RespondCompensationOffsetConsentRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var claim = await dbContext.CompensationClaims
            .FirstOrDefaultAsync(c => c.Id == claimId && c.CustomerId == customerId, cancellationToken)
            ?? throw AppException.FromError(CompensationClaimErrors.NotFound);

        if (!CompensationClaimStatusConstants.OpenForAssessment.Contains(claim.Status))
            throw AppException.FromError(CompensationClaimErrors.InvalidStatusForAction);

        if (!claim.OffsetProposedAmount.HasValue || claim.OffsetConsentStatus == CompensationOffsetConsentStatusConstants.None)
            throw AppException.FromError(CompensationClaimErrors.OffsetNotProposed);

        if (claim.OffsetConsentStatus is CompensationOffsetConsentStatusConstants.Consented or CompensationOffsetConsentStatusConstants.Declined)
            throw AppException.FromError(CompensationClaimErrors.OffsetConsentAlreadyRecorded);

        var note = NormalizeOptionalText(request.Note, CompensationClaimRulesConstants.MaxSummaryLength);
        var proofUrl = NormalizeOptionalSafeUrl(request.ProofDocumentUrl);
        var now = DateTimeOffset.UtcNow;

        CompensationClaimEvidence? attachedEvidence = null;
        if (request.Evidence is not null)
        {
            attachedEvidence = ValidateAndCreateEvidence(request.Evidence, customerId, RoleConstants.Customer, now);
            attachedEvidence.ClaimId = claim.Id;
            dbContext.CompensationClaimEvidences.Add(attachedEvidence);
            proofUrl ??= attachedEvidence.ObjectUrl;
        }

        var oldState = SerializeClaimAuditState(claim);

        claim.OffsetConsentedAt = now;
        claim.OffsetConsentedBy = customerId;
        claim.OffsetConsentNote = note;
        if (proofUrl is not null)
            claim.ProofDocumentUrl = proofUrl;

        if (request.Consent)
        {
            claim.OffsetConsentStatus = CompensationOffsetConsentStatusConstants.Consented;
            // Record exact consented offset figure separately; NEVER auto-calculate CashPayoutAmount.
            claim.OffsetAmount = claim.OffsetProposedAmount.Value;
        }
        else
        {
            claim.OffsetConsentStatus = CompensationOffsetConsentStatusConstants.Declined;
            claim.OffsetAmount = null;
        }

        claim.UpdatedAt = now;

        dbContext.AuditLogs.Add(BuildAuditLog(
            claim,
            actorUserId: customerId,
            actorRole: RoleConstants.Customer,
            action: request.Consent ? AuditActionConstants.OffsetConsent : AuditActionConstants.OffsetDecline,
            oldStateJson: oldState,
            newStateJson: SerializeClaimAuditState(claim, extra: new
            {
                consent = request.Consent,
                note,
                proofDocumentUrl = claim.ProofDocumentUrl,
                attachedEvidenceFile = attachedEvidence?.FileName
            }),
            occurredAt: now));

        await dbContext.SaveChangesAsync(cancellationToken);

        return await LoadClaimDetailAsync(claim.Id, cancellationToken);
    }

    public async Task<CompensationClaimDetailDto> WithdrawClaimAsync(
        long customerId,
        long claimId,
        WithdrawCompensationClaimRequest request,
        CancellationToken cancellationToken = default)
    {
        var claim = await dbContext.CompensationClaims
            .FirstOrDefaultAsync(c => c.Id == claimId && c.CustomerId == customerId, cancellationToken)
            ?? throw AppException.FromError(CompensationClaimErrors.NotFound);

        if (!CompensationClaimStatusConstants.Withdrawable.Contains(claim.Status))
            throw AppException.FromError(CompensationClaimErrors.InvalidStatusForAction);

        var reason = NormalizeOptionalText(request?.Reason, CompensationClaimRulesConstants.MaxSummaryLength);
        var now = DateTimeOffset.UtcNow;
        var oldState = SerializeClaimAuditState(claim);

        claim.Status = CompensationClaimStatusConstants.Withdrawn;
        claim.WithdrawnAt = now;
        claim.WithdrawReason = reason;
        claim.UpdatedAt = now;

        dbContext.AuditLogs.Add(BuildAuditLog(
            claim,
            actorUserId: customerId,
            actorRole: RoleConstants.Customer,
            action: AuditActionConstants.Withdraw,
            oldStateJson: oldState,
            newStateJson: SerializeClaimAuditState(claim, extra: new { withdrawReason = reason }),
            occurredAt: now));

        await dbContext.SaveChangesAsync(cancellationToken);

        return await LoadClaimDetailAsync(claim.Id, cancellationToken);
    }

    // ==========================================
    // 2. Staff Field Incident Report & Evidence (Facility-Scoped)
    // ==========================================

    public async Task<PagedResult<CompensationClaimSummaryDto>> GetStaffFacilityClaimsAsync(
        long employeeUserId,
        CompensationClaimQueryParameters query,
        CancellationToken cancellationToken = default)
    {
        var assignedIds = await GetActiveAssignedFacilityIdsAsync(employeeUserId, cancellationToken);
        if (assignedIds.Count == 0)
            throw AppException.FromError(CompensationClaimErrors.NotAssignedToFacility);

        if (query.FacilityId.HasValue && !assignedIds.Contains(query.FacilityId.Value))
            throw AppException.FromError(CompensationClaimErrors.NotAssignedToFacility);

        var baseQuery = dbContext.CompensationClaims
            .AsNoTracking()
            .Where(c => assignedIds.Contains(c.FacilityId));

        return await QueryClaimSummariesAsync(baseQuery, query, cancellationToken);
    }

    public async Task<CompensationClaimDetailDto> GetStaffClaimDetailAsync(
        long employeeUserId,
        long claimId,
        CancellationToken cancellationToken = default)
    {
        var facilityId = await GetClaimFacilityIdOrThrowAsync(claimId, cancellationToken);
        await EnsureActiveFacilityAssignmentAsync(employeeUserId, facilityId, cancellationToken);

        return await LoadClaimDetailAsync(claimId, cancellationToken);
    }

    public async Task<CompensationClaimDetailDto> RecordIncidentReportAsync(
        long employeeUserId,
        long claimId,
        RecordStaffIncidentReportRequest request,
        string actorRole,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var summary = NormalizeRequiredText(request.Summary, CompensationClaimRulesConstants.MaxSummaryLength, CompensationClaimErrors.InvalidIncidentSummary);
        var details = NormalizeOptionalText(request.Details, CompensationClaimRulesConstants.MaxDescriptionLength);

        var claim = await dbContext.CompensationClaims
            .FirstOrDefaultAsync(c => c.Id == claimId, cancellationToken)
            ?? throw AppException.FromError(CompensationClaimErrors.NotFound);

        await EnsureActiveFacilityAssignmentAsync(employeeUserId, claim.FacilityId, cancellationToken);

        if (!CompensationClaimStatusConstants.OpenForIncidentReport.Contains(claim.Status))
            throw AppException.FromError(CompensationClaimErrors.InvalidStatusForAction);

        if (request.InspectionId.HasValue)
        {
            var inspectionExists = await dbContext.Inspections
                .AsNoTracking()
                .AnyAsync(i => i.Id == request.InspectionId.Value
                            && i.FacilityId == claim.FacilityId
                            && i.AgreementId == claim.AgreementId, cancellationToken);

            if (!inspectionExists)
                throw AppException.FromError(CompensationClaimErrors.InspectionNotFound);
        }

        var normalizedRole = NormalizeInternalActorRole(actorRole, RoleConstants.FacilityStaff);
        var now = DateTimeOffset.UtcNow;
        var addedEvidences = BuildEvidenceEntities(request.Evidences, employeeUserId, normalizedRole, now);
        foreach (var ev in addedEvidences)
        {
            ev.ClaimId = claim.Id;
            dbContext.CompensationClaimEvidences.Add(ev);
        }

        var oldState = SerializeClaimAuditState(claim);

        claim.IncidentReportedBy = employeeUserId;
        claim.IncidentReportedAt = now;
        claim.IncidentObservedAt = request.ObservedAt?.ToUniversalTime() ?? claim.IncidentObservedAt;
        claim.IncidentReportSummary = summary;
        claim.IncidentReportDetails = details;
        claim.IncidentInspectionId = request.InspectionId ?? claim.IncidentInspectionId;

        if (claim.Status == CompensationClaimStatusConstants.Submitted)
            claim.Status = CompensationClaimStatusConstants.EvidenceGathering;

        claim.UpdatedAt = now;

        dbContext.AuditLogs.Add(BuildAuditLog(
            claim,
            actorUserId: employeeUserId,
            actorRole: normalizedRole,
            action: AuditActionConstants.IncidentReport,
            oldStateJson: oldState,
            newStateJson: SerializeClaimAuditState(claim, extra: new
            {
                incidentReportSummary = summary,
                incidentInspectionId = claim.IncidentInspectionId,
                addedEvidenceCount = addedEvidences.Count
            }),
            occurredAt: now));

        await dbContext.SaveChangesAsync(cancellationToken);

        return await LoadClaimDetailAsync(claim.Id, cancellationToken);
    }

    public async Task<CompensationClaimEvidenceDto> AddStaffEvidenceAsync(
        long employeeUserId,
        long claimId,
        AddCompensationClaimEvidenceRequest request,
        string actorRole,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var claim = await dbContext.CompensationClaims
            .FirstOrDefaultAsync(c => c.Id == claimId, cancellationToken)
            ?? throw AppException.FromError(CompensationClaimErrors.NotFound);

        await EnsureActiveFacilityAssignmentAsync(employeeUserId, claim.FacilityId, cancellationToken);

        var normalizedRole = NormalizeInternalActorRole(actorRole, RoleConstants.FacilityStaff);
        return await AppendEvidenceInternalAsync(claim, employeeUserId, normalizedRole, request, cancellationToken);
    }

    // ==========================================
    // 3. Manager Cause Verification & Manual Assessment (Facility-Scoped)
    // ==========================================

    public async Task<PagedResult<CompensationClaimSummaryDto>> GetManagerFacilityClaimsAsync(
        long managerUserId,
        long facilityId,
        CompensationClaimQueryParameters query,
        CancellationToken cancellationToken = default)
    {
        await EnsureFacilityExistsAndAssignedAsync(managerUserId, facilityId, cancellationToken);

        query ??= new CompensationClaimQueryParameters();
        query.FacilityId = facilityId;

        var baseQuery = dbContext.CompensationClaims
            .AsNoTracking()
            .Where(c => c.FacilityId == facilityId);

        return await QueryClaimSummariesAsync(baseQuery, query, cancellationToken);
    }

    public async Task<CompensationClaimDetailDto> GetManagerClaimDetailAsync(
        long managerUserId,
        long claimId,
        CancellationToken cancellationToken = default)
    {
        var facilityId = await GetClaimFacilityIdOrThrowAsync(claimId, cancellationToken);
        await EnsureActiveFacilityAssignmentAsync(managerUserId, facilityId, cancellationToken);

        return await LoadClaimDetailAsync(claimId, cancellationToken);
    }

    public async Task<CompensationClaimEvidenceDto> AddManagerEvidenceAsync(
        long managerUserId,
        long claimId,
        AddCompensationClaimEvidenceRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var claim = await dbContext.CompensationClaims
            .FirstOrDefaultAsync(c => c.Id == claimId, cancellationToken)
            ?? throw AppException.FromError(CompensationClaimErrors.NotFound);

        await EnsureActiveFacilityAssignmentAsync(managerUserId, claim.FacilityId, cancellationToken);

        return await AppendEvidenceInternalAsync(claim, managerUserId, RoleConstants.FacilityManager, request, cancellationToken);
    }

    public async Task<CompensationClaimDetailDto> AssessClaimAsync(
        long managerUserId,
        long claimId,
        AssessCompensationClaimRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var rootCause = NormalizeRequiredText(request.RootCauseSummary, CompensationClaimRulesConstants.MaxNoteLength, CompensationClaimErrors.InvalidRootCause);
        var liability = request.LiabilityFinding?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!CompensationLiabilityFindingConstants.All.Contains(liability))
            throw AppException.FromError(CompensationClaimErrors.InvalidLiabilityFinding);

        var notes = NormalizeOptionalText(request.AssessmentNotes, CompensationClaimRulesConstants.MaxDescriptionLength);
        var proofUrl = NormalizeOptionalSafeUrl(request.ProofDocumentUrl);

        if (request.AssessedAmount.HasValue && request.AssessedAmount.Value < 0m)
            throw AppException.FromError(CompensationClaimErrors.InvalidAmount);

        if (request.ReadyForFinalApproval && !request.AssessedAmount.HasValue)
            throw AppException.FromError(CompensationClaimErrors.AssessedAmountRequiredForFinalQueue);

        if (request.OffsetProposedAmount.HasValue)
        {
            if (request.OffsetProposedAmount.Value <= 0m)
                throw AppException.FromError(CompensationClaimErrors.InvalidOffsetProposedAmount);

            if (!request.AssessedAmount.HasValue)
                throw AppException.FromError(CompensationClaimErrors.OffsetRequiresAssessedAmount);

            if (request.OffsetProposedAmount.Value > request.AssessedAmount.Value)
                throw AppException.FromError(CompensationClaimErrors.OffsetExceedsAssessedAmount);
        }

        var claim = await dbContext.CompensationClaims
            .FirstOrDefaultAsync(c => c.Id == claimId, cancellationToken)
            ?? throw AppException.FromError(CompensationClaimErrors.NotFound);

        await EnsureActiveFacilityAssignmentAsync(managerUserId, claim.FacilityId, cancellationToken);

        if (!CompensationClaimStatusConstants.OpenForAssessment.Contains(claim.Status))
            throw AppException.FromError(CompensationClaimErrors.InvalidStatusForAction);

        if (request.OffsetTargetInvoiceId.HasValue)
        {
            var invoice = await dbContext.Invoices
                .AsNoTracking()
                .FirstOrDefaultAsync(inv => inv.Id == request.OffsetTargetInvoiceId.Value, cancellationToken)
                ?? throw AppException.FromError(CompensationClaimErrors.InvoiceNotFound);

            if (invoice.CustomerId != claim.CustomerId ||
                (invoice.AgreementId.HasValue && invoice.AgreementId.Value != claim.AgreementId))
            {
                throw AppException.FromError(CompensationClaimErrors.InvoiceAgreementMismatch);
            }
        }

        var now = DateTimeOffset.UtcNow;
        var oldState = SerializeClaimAuditState(claim);

        var financialsChanged =
            claim.AssessedAmount != request.AssessedAmount ||
            claim.OffsetProposedAmount != request.OffsetProposedAmount ||
            claim.OffsetTargetInvoiceId != request.OffsetTargetInvoiceId;

        claim.AssessedBy = managerUserId;
        claim.AssessedAt = now;
        claim.RootCauseSummary = rootCause;
        claim.LiabilityFinding = liability;
        claim.AssessmentNotes = notes;
        // Strictly manual assessment figure; NO formula, NO cap, NO auto-estimation.
        claim.AssessedAmount = request.AssessedAmount;

        if (proofUrl is not null)
            claim.ProofDocumentUrl = proofUrl;

        var consentReset = false;
        if (request.OffsetProposedAmount.HasValue)
        {
            claim.OffsetProposedAmount = request.OffsetProposedAmount.Value;
            claim.OffsetTargetInvoiceId = request.OffsetTargetInvoiceId;

            // Preserve prior consent ONLY if the assessed amount, proposed offset, and target invoice are unchanged.
            if (claim.OffsetConsentStatus != CompensationOffsetConsentStatusConstants.Consented || financialsChanged)
            {
                consentReset = claim.OffsetConsentStatus == CompensationOffsetConsentStatusConstants.Consented;
                claim.OffsetConsentStatus = CompensationOffsetConsentStatusConstants.PendingCustomerConsent;
                claim.OffsetAmount = null;
                claim.OffsetConsentedAt = null;
                claim.OffsetConsentedBy = null;
                claim.OffsetConsentNote = null;
            }
        }
        else
        {
            consentReset = claim.OffsetConsentStatus == CompensationOffsetConsentStatusConstants.Consented;
            claim.OffsetProposedAmount = null;
            claim.OffsetTargetInvoiceId = null;
            claim.OffsetConsentStatus = CompensationOffsetConsentStatusConstants.None;
            claim.OffsetAmount = null;
            claim.OffsetConsentedAt = null;
            claim.OffsetConsentedBy = null;
            claim.OffsetConsentNote = null;
        }

        // Neutral state: does NOT lock final financial approval to a specific role (blocked on G3-AUTH-01).
        claim.Status = request.ReadyForFinalApproval
            ? CompensationClaimStatusConstants.AwaitingFinalApproval
            : CompensationClaimStatusConstants.UnderAssessment;

        // CashPayoutAmount remains NULL; NEVER auto-computed as AssessedAmount - OffsetAmount.
        claim.UpdatedAt = now;

        dbContext.AuditLogs.Add(BuildAuditLog(
            claim,
            actorUserId: managerUserId,
            actorRole: RoleConstants.FacilityManager,
            action: AuditActionConstants.Assess,
            oldStateJson: oldState,
            newStateJson: SerializeClaimAuditState(claim, extra: new
            {
                readyForFinalApproval = request.ReadyForFinalApproval,
                priorOffsetConsentReset = consentReset
            }),
            occurredAt: now));

        await dbContext.SaveChangesAsync(cancellationToken);

        return await LoadClaimDetailAsync(claim.Id, cancellationToken);
    }

    public async Task<IReadOnlyList<CompensationClaimAuditEntryDto>> GetManagerClaimAuditAsync(
        long managerUserId,
        long claimId,
        CancellationToken cancellationToken = default)
    {
        var facilityId = await GetClaimFacilityIdOrThrowAsync(claimId, cancellationToken);
        await EnsureActiveFacilityAssignmentAsync(managerUserId, facilityId, cancellationToken);

        return await LoadClaimAuditTrailAsync(claimId, cancellationToken);
    }

    // ==========================================
    // 4. Independent Final Financial Approval & Payout (Business Operations Manager — Option A)
    // ==========================================

    public async Task<CompensationClaimDetailDto> DecideFinalClaimAsync(
        long operationsUserId,
        long claimId,
        FinalDecideCompensationClaimRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var decision = request.Decision?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!CompensationFinalDecisionConstants.All.Contains(decision))
            throw AppException.FromError(CompensationClaimErrors.InvalidFinalDecision);

        var note = NormalizeOptionalText(request.Note, CompensationClaimRulesConstants.MaxNoteLength);
        if (decision is CompensationFinalDecisionConstants.Rejected or CompensationFinalDecisionConstants.ReturnForReassessment
            && string.IsNullOrWhiteSpace(note))
        {
            throw AppException.FromError(CompensationClaimErrors.DecisionNoteRequired);
        }

        var claim = await dbContext.CompensationClaims
            .FirstOrDefaultAsync(c => c.Id == claimId, cancellationToken)
            ?? throw AppException.FromError(CompensationClaimErrors.NotFound);

        if (!CompensationClaimStatusConstants.OpenForFinalDecision.Contains(claim.Status))
            throw AppException.FromError(CompensationClaimErrors.InvalidStatusForAction);

        // Enforce Separation of Duties (defense-in-depth): the user who authored the assessment cannot approve it.
        if (decision == CompensationFinalDecisionConstants.Approved && claim.AssessedBy == operationsUserId)
            throw AppException.FromError(CompensationClaimErrors.SelfApprovalNotAllowed);

        if (decision == CompensationFinalDecisionConstants.Approved)
        {
            if (!claim.AssessedAmount.HasValue)
                throw AppException.FromError(CompensationClaimErrors.AssessedAmountRequiredForFinalQueue);

            if (claim.OffsetConsentStatus == CompensationOffsetConsentStatusConstants.PendingCustomerConsent)
                throw AppException.FromError(CompensationClaimErrors.OffsetConsentPending);
        }

        var now = DateTimeOffset.UtcNow;
        var oldState = SerializeClaimAuditState(claim);

        string auditAction;
        switch (decision)
        {
            case CompensationFinalDecisionConstants.Approved:
                claim.Status = CompensationClaimStatusConstants.Approved;
                claim.FinalDecisionBy = operationsUserId;
                claim.FinalDecisionRole = RoleConstants.BusinessOperationsManager;
                claim.FinalDecisionAt = now;
                claim.FinalDecisionNote = note;
                auditAction = AuditActionConstants.Approve;
                break;

            case CompensationFinalDecisionConstants.Rejected:
                claim.Status = CompensationClaimStatusConstants.Rejected;
                claim.FinalDecisionBy = operationsUserId;
                claim.FinalDecisionRole = RoleConstants.BusinessOperationsManager;
                claim.FinalDecisionAt = now;
                claim.FinalDecisionNote = note;
                auditAction = AuditActionConstants.Reject;
                break;

            case CompensationFinalDecisionConstants.ReturnForReassessment:
                claim.Status = CompensationClaimStatusConstants.UnderAssessment;
                claim.FinalDecisionBy = operationsUserId;
                claim.FinalDecisionRole = RoleConstants.BusinessOperationsManager;
                claim.FinalDecisionAt = now;
                claim.FinalDecisionNote = note;
                auditAction = AuditActionConstants.ReturnForReassessment;
                break;

            default:
                throw AppException.FromError(CompensationClaimErrors.InvalidFinalDecision);
        }

        // CashPayoutAmount remains manual & untouched during final decision (never auto-computed).
        claim.UpdatedAt = now;

        dbContext.AuditLogs.Add(BuildAuditLog(
            claim,
            actorUserId: operationsUserId,
            actorRole: RoleConstants.BusinessOperationsManager,
            action: auditAction,
            oldStateJson: oldState,
            newStateJson: SerializeClaimAuditState(claim, extra: new
            {
                decision,
                decisionNote = note
            }),
            occurredAt: now));

        await dbContext.SaveChangesAsync(cancellationToken);

        return await LoadClaimDetailAsync(claim.Id, cancellationToken);
    }

    public async Task<CompensationClaimDetailDto> RecordPayoutAsync(
        long operationsUserId,
        long claimId,
        RecordCompensationPayoutRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.CashPayoutAmount < 0m)
            throw AppException.FromError(CompensationClaimErrors.InvalidAmount);

        var payoutRef = string.IsNullOrWhiteSpace(request.PayoutReference)
            ? null
            : request.PayoutReference.Trim();

        if (payoutRef is not null && payoutRef.Length > CompensationClaimRulesConstants.MaxPayoutReferenceLength)
            throw AppException.FromError(CompensationClaimErrors.InvalidPayoutReference);

        if (request.CashPayoutAmount > 0m && payoutRef is null)
            throw AppException.FromError(CompensationClaimErrors.PayoutReferenceRequired);

        var note = NormalizeOptionalText(request.Note, CompensationClaimRulesConstants.MaxSummaryLength);
        var proofUrl = NormalizeOptionalSafeUrl(request.ProofDocumentUrl);

        if (proofUrl is null && request.Evidence is null)
            throw AppException.FromError(CompensationClaimErrors.PayoutProofRequired);

        var claim = await dbContext.CompensationClaims
            .FirstOrDefaultAsync(c => c.Id == claimId, cancellationToken)
            ?? throw AppException.FromError(CompensationClaimErrors.NotFound);

        if (!CompensationClaimStatusConstants.OpenForPayout.Contains(claim.Status))
            throw AppException.FromError(CompensationClaimErrors.InvalidStatusForAction);

        if (!claim.AssessedAmount.HasValue)
            throw AppException.FromError(CompensationClaimErrors.AssessedAmountRequiredForFinalQueue);

        // Enforce pure accounting control: cumulative manual cash payout + consented offset cannot exceed approved AssessedAmount.
        // Still NEVER auto-computes CashPayoutAmount and NEVER inserts into core.refunds or mutates core.invoices.
        var previousCashPaid = claim.CashPayoutAmount ?? 0m;
        var cumulativeCashPaid = previousCashPaid + request.CashPayoutAmount;
        var consentedOffset = claim.OffsetConsentStatus == CompensationOffsetConsentStatusConstants.Consented
            ? (claim.OffsetAmount ?? 0m)
            : 0m;

        if (cumulativeCashPaid + consentedOffset > claim.AssessedAmount.Value)
            throw AppException.FromError(CompensationClaimErrors.PayoutExceedsAssessedAmount);

        var now = DateTimeOffset.UtcNow;
        var paidAt = request.PaidAt?.ToUniversalTime() ?? now;

        CompensationClaimEvidence? attachedEvidence = null;
        if (request.Evidence is not null)
        {
            attachedEvidence = ValidateAndCreateEvidence(
                request.Evidence, operationsUserId, RoleConstants.BusinessOperationsManager, now);
            attachedEvidence.ClaimId = claim.Id;
            dbContext.CompensationClaimEvidences.Add(attachedEvidence);
            proofUrl ??= attachedEvidence.ObjectUrl;
        }

        var oldState = SerializeClaimAuditState(claim);

        claim.CashPayoutAmount = cumulativeCashPaid;
        if (payoutRef is not null)
            claim.PayoutReference = payoutRef;
        claim.PayoutPaidAt = paidAt;
        claim.PayoutRecordedBy = operationsUserId;
        claim.ProofDocumentUrl = proofUrl ?? claim.ProofDocumentUrl;
        claim.Status = request.MarkAsSettled
            ? CompensationClaimStatusConstants.Settled
            : CompensationClaimStatusConstants.PartiallySettled;
        claim.UpdatedAt = now;

        dbContext.AuditLogs.Add(BuildAuditLog(
            claim,
            actorUserId: operationsUserId,
            actorRole: RoleConstants.BusinessOperationsManager,
            action: AuditActionConstants.RecordPayout,
            oldStateJson: oldState,
            newStateJson: SerializeClaimAuditState(claim, extra: new
            {
                disbursementAmount = request.CashPayoutAmount,
                cumulativeCashPayoutAmount = cumulativeCashPaid,
                consentedOffsetAmount = consentedOffset,
                payoutReference = claim.PayoutReference,
                payoutPaidAt = paidAt,
                markAsSettled = request.MarkAsSettled,
                note,
                attachedEvidenceFile = attachedEvidence?.FileName
            }),
            occurredAt: now));

        await dbContext.SaveChangesAsync(cancellationToken);

        return await LoadClaimDetailAsync(claim.Id, cancellationToken);
    }

    // ==========================================
    // 5. Global Read-Only Audit Queries (Admin / Operations)
    // ==========================================

    public async Task<PagedResult<CompensationClaimSummaryDto>> GetGlobalClaimsAuditAsync(
        CompensationClaimQueryParameters query,
        CancellationToken cancellationToken = default)
    {
        var baseQuery = dbContext.CompensationClaims.AsNoTracking();
        return await QueryClaimSummariesAsync(baseQuery, query, cancellationToken);
    }

    public async Task<CompensationClaimDetailDto> GetGlobalClaimDetailAuditAsync(
        long claimId,
        CancellationToken cancellationToken = default)
    {
        _ = await GetClaimFacilityIdOrThrowAsync(claimId, cancellationToken);
        return await LoadClaimDetailAsync(claimId, cancellationToken);
    }

    public async Task<IReadOnlyList<CompensationClaimAuditEntryDto>> GetGlobalClaimAuditTrailAsync(
        long claimId,
        CancellationToken cancellationToken = default)
    {
        _ = await GetClaimFacilityIdOrThrowAsync(claimId, cancellationToken);
        return await LoadClaimAuditTrailAsync(claimId, cancellationToken);
    }

    // ==========================================
    // Internal Helpers
    // ==========================================

    private async Task<CompensationClaimEvidenceDto> AppendEvidenceInternalAsync(
        CompensationClaim claim,
        long actorUserId,
        string actorRole,
        AddCompensationClaimEvidenceRequest request,
        CancellationToken cancellationToken)
    {
        if (!CompensationClaimStatusConstants.OpenForEvidence.Contains(claim.Status))
            throw AppException.FromError(CompensationClaimErrors.InvalidStatusForAction);

        var now = DateTimeOffset.UtcNow;
        var evidence = ValidateAndCreateEvidence(request, actorUserId, actorRole, now);
        evidence.ClaimId = claim.Id;

        var oldState = SerializeClaimAuditState(claim);
        dbContext.CompensationClaimEvidences.Add(evidence);
        claim.UpdatedAt = now;

        await dbContext.SaveChangesAsync(cancellationToken);

        dbContext.AuditLogs.Add(BuildAuditLog(
            claim,
            actorUserId: actorUserId,
            actorRole: actorRole,
            action: AuditActionConstants.AddEvidence,
            oldStateJson: oldState,
            newStateJson: SerializeClaimAuditState(claim, extra: new
            {
                evidenceId = evidence.Id,
                evidence.DocumentType,
                evidence.Title,
                evidence.FileName,
                evidence.ObjectUrl
            }),
            occurredAt: now));

        await dbContext.SaveChangesAsync(cancellationToken);

        var uploaderName = await ResolveUserDisplayNameAsync(actorUserId, cancellationToken);
        return new CompensationClaimEvidenceDto(
            Id: evidence.Id,
            ClaimId: evidence.ClaimId,
            UploadedBy: evidence.UploadedBy,
            UploadedByRole: evidence.UploadedByRole,
            UploadedByName: uploaderName,
            DocumentType: evidence.DocumentType,
            Title: evidence.Title,
            Description: evidence.Description,
            FileName: evidence.FileName,
            MimeType: evidence.MimeType,
            FileSizeBytes: evidence.FileSizeBytes,
            ObjectUrl: evidence.ObjectUrl,
            Sha256: evidence.Sha256,
            CreatedAt: evidence.CreatedAt);
    }

    private async Task<PagedResult<CompensationClaimSummaryDto>> QueryClaimSummariesAsync(
        IQueryable<CompensationClaim> baseQuery,
        CompensationClaimQueryParameters? query,
        CancellationToken cancellationToken)
    {
        query ??= new CompensationClaimQueryParameters();

        if (query.FacilityId.HasValue)
            baseQuery = baseQuery.Where(c => c.FacilityId == query.FacilityId.Value);

        if (query.AgreementId.HasValue)
            baseQuery = baseQuery.Where(c => c.AgreementId == query.AgreementId.Value);

        if (query.TicketId.HasValue)
            baseQuery = baseQuery.Where(c => c.TicketId == query.TicketId.Value);

        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            var status = query.Status.Trim().ToLowerInvariant();
            if (!CompensationClaimStatusConstants.All.Contains(status))
                throw AppException.FromError(CompensationClaimErrors.InvalidStatusFilter);

            baseQuery = baseQuery.Where(c => c.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(query.OffsetConsentStatus))
        {
            var consent = query.OffsetConsentStatus.Trim().ToLowerInvariant();
            if (!CompensationOffsetConsentStatusConstants.All.Contains(consent))
                throw AppException.FromError(CompensationClaimErrors.InvalidOffsetConsentFilter);

            baseQuery = baseQuery.Where(c => c.OffsetConsentStatus == consent);
        }

        var pageNumber = Math.Max(1, query.PageNumber);
        var pageSize = Math.Clamp(
            query.PageSize <= 0 ? CompensationClaimRulesConstants.DefaultPageSize : query.PageSize,
            1,
            CompensationClaimRulesConstants.MaxPageSize);

        var totalCount = await baseQuery.CountAsync(cancellationToken);

        var rows = await baseQuery
            .OrderByDescending(c => c.CreatedAt)
            .ThenByDescending(c => c.Id)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Select(c => new
            {
                c.Id,
                c.ClaimNo,
                c.FacilityId,
                FacilityName = c.Facility != null ? c.Facility.Name : null,
                c.AgreementId,
                AgreementNo = c.Agreement != null ? c.Agreement.AgreementNo : null,
                c.CustomerId,
                CustomerName = c.Customer != null ? c.Customer.FullName : null,
                c.TicketId,
                TicketNo = c.Ticket != null ? c.Ticket.TicketNo : null,
                c.StorageUnitId,
                UnitCode = c.StorageUnit != null ? c.StorageUnit.UnitCode : null,
                c.Title,
                c.Status,
                c.Currency,
                c.RequestedAmount,
                c.AssessedAmount,
                c.OffsetProposedAmount,
                c.OffsetAmount,
                c.OffsetConsentStatus,
                c.CashPayoutAmount,
                c.LiabilityFinding,
                UnverifiedItemsCount = c.Items.Count(i => i.VerificationStatusSnapshot == StoredItemVerificationStatusConstants.Unverified),
                ItemCount = c.Items.Count,
                EvidenceCount = c.Evidences.Count,
                c.CreatedAt,
                c.UpdatedAt
            })
            .ToListAsync(cancellationToken);

        var items = rows.Select(r => new CompensationClaimSummaryDto(
            Id: r.Id,
            ClaimNo: r.ClaimNo,
            FacilityId: r.FacilityId,
            FacilityName: r.FacilityName,
            AgreementId: r.AgreementId,
            AgreementNo: r.AgreementNo,
            CustomerId: r.CustomerId,
            CustomerName: r.CustomerName,
            TicketId: r.TicketId,
            TicketNo: r.TicketNo,
            StorageUnitId: r.StorageUnitId,
            UnitCode: r.UnitCode,
            Title: r.Title,
            Status: r.Status,
            Currency: r.Currency,
            RequestedAmount: r.RequestedAmount,
            AssessedAmount: r.AssessedAmount,
            OffsetProposedAmount: r.OffsetProposedAmount,
            OffsetAmount: r.OffsetAmount,
            OffsetConsentStatus: r.OffsetConsentStatus,
            CashPayoutAmount: r.CashPayoutAmount,
            LiabilityFinding: r.LiabilityFinding,
            HasUnverifiedItems: r.UnverifiedItemsCount > 0,
            UnverifiedItemsCount: r.UnverifiedItemsCount,
            ItemCount: r.ItemCount,
            EvidenceCount: r.EvidenceCount,
            CreatedAt: r.CreatedAt,
            UpdatedAt: r.UpdatedAt)).ToList();

        return new PagedResult<CompensationClaimSummaryDto>(items, totalCount, pageNumber, pageSize);
    }

    private async Task<CompensationClaimDetailDto> LoadClaimDetailAsync(long claimId, CancellationToken cancellationToken)
    {
        var claim = await dbContext.CompensationClaims
            .AsNoTracking()
            .Include(c => c.Facility)
            .Include(c => c.Agreement)
            .Include(c => c.Customer)
            .Include(c => c.Ticket)
            .Include(c => c.StorageUnit)
            .Include(c => c.OffsetTargetInvoice)
            .Include(c => c.IncidentReportedByNavigation!).ThenInclude(u => u.EmployeeProfile)
            .Include(c => c.AssessedByNavigation!).ThenInclude(u => u.EmployeeProfile)
            .Include(c => c.Items)
            .Include(c => c.Evidences).ThenInclude(e => e.UploadedByNavigation!).ThenInclude(u => u.EmployeeProfile)
            .Include(c => c.Evidences).ThenInclude(e => e.UploadedByNavigation!).ThenInclude(u => u.CustomerProfile)
            .FirstOrDefaultAsync(c => c.Id == claimId, cancellationToken)
            ?? throw AppException.FromError(CompensationClaimErrors.NotFound);

        var auditTrail = await LoadClaimAuditTrailAsync(claimId, cancellationToken);

        var itemDtos = claim.Items
            .OrderBy(i => i.Id)
            .Select(i => new CompensationClaimItemDto(
                Id: i.Id,
                ClaimId: i.ClaimId,
                StoredItemId: i.StoredItemId,
                ItemSource: i.ItemSource,
                ItemNameSnapshot: i.ItemNameSnapshot,
                CategorySnapshot: i.CategorySnapshot,
                QuantityClaimed: i.QuantityClaimed,
                VerificationStatusSnapshot: i.VerificationStatusSnapshot,
                DeclarationSourceSnapshot: i.DeclarationSourceSnapshot,
                DeclaredEstimatedValueSnapshot: i.DeclaredEstimatedValueSnapshot,
                DamageDescription: i.DamageDescription,
                RequestedItemAmount: i.RequestedItemAmount,
                CreatedAt: i.CreatedAt))
            .ToList();

        var evidenceDtos = claim.Evidences
            .OrderBy(e => e.CreatedAt)
            .ThenBy(e => e.Id)
            .Select(e => new CompensationClaimEvidenceDto(
                Id: e.Id,
                ClaimId: e.ClaimId,
                UploadedBy: e.UploadedBy,
                UploadedByRole: e.UploadedByRole,
                UploadedByName: e.UploadedByNavigation?.EmployeeProfile?.FullName
                                ?? e.UploadedByNavigation?.CustomerProfile?.FullName
                                ?? e.UploadedByNavigation?.Email,
                DocumentType: e.DocumentType,
                Title: e.Title,
                Description: e.Description,
                FileName: e.FileName,
                MimeType: e.MimeType,
                FileSizeBytes: e.FileSizeBytes,
                ObjectUrl: e.ObjectUrl,
                Sha256: e.Sha256,
                CreatedAt: e.CreatedAt))
            .ToList();

        var unverifiedCount = itemDtos.Count(i =>
            string.Equals(i.VerificationStatusSnapshot, StoredItemVerificationStatusConstants.Unverified, StringComparison.OrdinalIgnoreCase));

        return new CompensationClaimDetailDto(
            Id: claim.Id,
            ClaimNo: claim.ClaimNo,
            FacilityId: claim.FacilityId,
            FacilityName: claim.Facility?.Name,
            AgreementId: claim.AgreementId,
            AgreementNo: claim.Agreement?.AgreementNo,
            CustomerId: claim.CustomerId,
            CustomerName: claim.Customer?.FullName,
            TicketId: claim.TicketId,
            TicketNo: claim.Ticket?.TicketNo,
            StorageUnitId: claim.StorageUnitId,
            UnitCode: claim.StorageUnit?.UnitCode,
            Title: claim.Title,
            IncidentDescription: claim.IncidentDescription,
            IncidentOccurredAt: claim.IncidentOccurredAt,
            Status: claim.Status,
            Currency: claim.Currency,
            RequestedAmount: claim.RequestedAmount,
            AssessedAmount: claim.AssessedAmount,
            OffsetProposedAmount: claim.OffsetProposedAmount,
            OffsetAmount: claim.OffsetAmount,
            OffsetTargetInvoiceId: claim.OffsetTargetInvoiceId,
            OffsetTargetInvoiceNo: claim.OffsetTargetInvoice?.InvoiceNo,
            OffsetConsentStatus: claim.OffsetConsentStatus,
            OffsetConsentedAt: claim.OffsetConsentedAt,
            OffsetConsentedBy: claim.OffsetConsentedBy,
            OffsetConsentNote: claim.OffsetConsentNote,
            CashPayoutAmount: claim.CashPayoutAmount,
            PayoutReference: claim.PayoutReference,
            PayoutPaidAt: claim.PayoutPaidAt,
            PayoutRecordedBy: claim.PayoutRecordedBy,
            ProofDocumentUrl: claim.ProofDocumentUrl,
            IncidentReportedBy: claim.IncidentReportedBy,
            IncidentReportedByName: claim.IncidentReportedByNavigation?.EmployeeProfile?.FullName
                                    ?? claim.IncidentReportedByNavigation?.Email,
            IncidentReportedAt: claim.IncidentReportedAt,
            IncidentObservedAt: claim.IncidentObservedAt,
            IncidentReportSummary: claim.IncidentReportSummary,
            IncidentReportDetails: claim.IncidentReportDetails,
            IncidentInspectionId: claim.IncidentInspectionId,
            AssessedBy: claim.AssessedBy,
            AssessedByName: claim.AssessedByNavigation?.EmployeeProfile?.FullName
                            ?? claim.AssessedByNavigation?.Email,
            AssessedAt: claim.AssessedAt,
            RootCauseSummary: claim.RootCauseSummary,
            LiabilityFinding: claim.LiabilityFinding,
            AssessmentNotes: claim.AssessmentNotes,
            FinalDecisionBy: claim.FinalDecisionBy,
            FinalDecisionRole: claim.FinalDecisionRole,
            FinalDecisionAt: claim.FinalDecisionAt,
            FinalDecisionNote: claim.FinalDecisionNote,
            WithdrawnAt: claim.WithdrawnAt,
            WithdrawReason: claim.WithdrawReason,
            HasUnverifiedItems: unverifiedCount > 0,
            UnverifiedItemsCount: unverifiedCount,
            StoredItemsSnapshotJson: claim.StoredItemsSnapshotJson,
            Items: itemDtos,
            Evidences: evidenceDtos,
            AuditTrail: auditTrail,
            CreatedAt: claim.CreatedAt,
            UpdatedAt: claim.UpdatedAt);
    }

    private async Task<IReadOnlyList<CompensationClaimAuditEntryDto>> LoadClaimAuditTrailAsync(
        long claimId,
        CancellationToken cancellationToken)
    {
        var entityId = claimId.ToString();
        var logs = await dbContext.AuditLogs
            .AsNoTracking()
            .Include(l => l.ActorUser!).ThenInclude(u => u.EmployeeProfile)
            .Include(l => l.ActorUser!).ThenInclude(u => u.CustomerProfile)
            .Where(l => l.EntityType == AuditEntityTypeConstants.CompensationClaim && l.EntityId == entityId)
            .OrderByDescending(l => l.OccurredAt)
            .ThenByDescending(l => l.Id)
            .ToListAsync(cancellationToken);

        return logs.Select(l => new CompensationClaimAuditEntryDto(
            AuditLogId: l.Id,
            ClaimId: claimId,
            Action: l.Action,
            ActorUserId: l.ActorUserId,
            ActorRole: l.ActorRole,
            ActorName: l.ActorUser?.EmployeeProfile?.FullName
                       ?? l.ActorUser?.CustomerProfile?.FullName
                       ?? l.ActorUser?.Email,
            OldValuesJson: l.OldValues,
            NewValuesJson: l.NewValues,
            OccurredAt: l.OccurredAt)).ToList();
    }

    private async Task<string?> ResolveUserDisplayNameAsync(long userId, CancellationToken cancellationToken)
    {
        var user = await dbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new
            {
                EmpName = u.EmployeeProfile != null ? u.EmployeeProfile.FullName : null,
                CustName = u.CustomerProfile != null ? u.CustomerProfile.FullName : null,
                u.Email
            })
            .FirstOrDefaultAsync(cancellationToken);

        return user?.EmpName ?? user?.CustName ?? user?.Email;
    }

    private async Task<long> GetClaimFacilityIdOrThrowAsync(long claimId, CancellationToken cancellationToken)
    {
        var facilityId = await dbContext.CompensationClaims
            .AsNoTracking()
            .Where(c => c.Id == claimId)
            .Select(c => (long?)c.FacilityId)
            .FirstOrDefaultAsync(cancellationToken);

        return facilityId ?? throw AppException.FromError(CompensationClaimErrors.NotFound);
    }

    private async Task<List<long>> GetActiveAssignedFacilityIdsAsync(long employeeUserId, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        return await dbContext.StaffFacilityAssignments
            .AsNoTracking()
            .Where(sfa => sfa.EmployeeId == employeeUserId && (sfa.EndsAt == null || sfa.EndsAt > now))
            .Select(sfa => sfa.FacilityId)
            .Distinct()
            .ToListAsync(cancellationToken);
    }

    private async Task EnsureActiveFacilityAssignmentAsync(long employeeUserId, long facilityId, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var assigned = await dbContext.StaffFacilityAssignments
            .AsNoTracking()
            .AnyAsync(sfa => sfa.EmployeeId == employeeUserId
                          && sfa.FacilityId == facilityId
                          && (sfa.EndsAt == null || sfa.EndsAt > now), cancellationToken);

        if (!assigned)
            throw AppException.FromError(CompensationClaimErrors.NotAssignedToFacility);
    }

    private async Task EnsureFacilityExistsAndAssignedAsync(long employeeUserId, long facilityId, CancellationToken cancellationToken)
    {
        var facilityExists = await dbContext.Facilities
            .AsNoTracking()
            .AnyAsync(f => f.Id == facilityId, cancellationToken);

        if (!facilityExists)
            throw AppException.FromError(ManagerErrors.FacilityNotFound);

        await EnsureActiveFacilityAssignmentAsync(employeeUserId, facilityId, cancellationToken);
    }

    private async Task<string> GenerateUniqueClaimNoAsync(DateTimeOffset utcNow, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var candidate = CompensationClaimRulesConstants.GenerateClaimNo(utcNow);
            var exists = await dbContext.CompensationClaims
                .AsNoTracking()
                .AnyAsync(c => c.ClaimNo == candidate, cancellationToken);
            if (!exists)
                return candidate;
        }

        return $"CLM-{utcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..12].ToUpperInvariant()}";
    }

    private static List<CompensationClaimItem> BuildClaimItems(
        IReadOnlyList<CreateCompensationClaimItemInput>? inputs,
        IReadOnlyDictionary<long, StoredItem> storedItemLookup,
        DateTimeOffset now)
    {
        if (inputs is null || inputs.Count == 0)
            return [];

        var result = new List<CompensationClaimItem>(inputs.Count);
        foreach (var input in inputs)
        {
            if (input.QuantityClaimed <= 0)
                throw AppException.FromError(CompensationClaimErrors.InvalidItemQuantity);

            if (input.RequestedItemAmount.HasValue && input.RequestedItemAmount.Value < 0m)
                throw AppException.FromError(CompensationClaimErrors.InvalidAmount);

            var damageDescription = NormalizeOptionalText(input.DamageDescription, CompensationClaimRulesConstants.MaxNoteLength);

            if (input.StoredItemId.HasValue)
            {
                if (!storedItemLookup.TryGetValue(input.StoredItemId.Value, out var storedItem))
                    throw AppException.FromError(CompensationClaimErrors.StoredItemNotFound);

                // Both 'verified' and 'unverified' stored items are explicitly permitted.
                var verificationSnapshot = string.Equals(
                    storedItem.VerificationStatus,
                    StoredItemVerificationStatusConstants.Verified,
                    StringComparison.OrdinalIgnoreCase)
                    ? StoredItemVerificationStatusConstants.Verified
                    : StoredItemVerificationStatusConstants.Unverified;

                var declarationSource = string.IsNullOrWhiteSpace(storedItem.DeclarationSource)
                    ? StoredItemDeclarationSourceConstants.CustomerDeclared
                    : storedItem.DeclarationSource.Trim();

                result.Add(new CompensationClaimItem
                {
                    StoredItemId = storedItem.Id,
                    ItemSource = CompensationClaimItemSourceConstants.StoredItem,
                    ItemNameSnapshot = storedItem.ItemName,
                    CategorySnapshot = storedItem.Category,
                    QuantityClaimed = input.QuantityClaimed,
                    VerificationStatusSnapshot = verificationSnapshot,
                    DeclarationSourceSnapshot = declarationSource,
                    DeclaredEstimatedValueSnapshot = storedItem.EstimatedValue,
                    DamageDescription = damageDescription,
                    RequestedItemAmount = input.RequestedItemAmount,
                    CreatedAt = now
                });
            }
            else
            {
                var itemName = NormalizeRequiredText(input.ItemName, CompensationClaimRulesConstants.MaxItemNameLength, CompensationClaimErrors.InvalidItemName);
                var category = NormalizeOptionalText(input.Category, CompensationClaimRulesConstants.MaxCategoryLength);

                result.Add(new CompensationClaimItem
                {
                    StoredItemId = null,
                    ItemSource = CompensationClaimItemSourceConstants.ClaimOnly,
                    ItemNameSnapshot = itemName,
                    CategorySnapshot = category,
                    QuantityClaimed = input.QuantityClaimed,
                    VerificationStatusSnapshot = StoredItemVerificationStatusConstants.Unverified,
                    DeclarationSourceSnapshot = CompensationClaimItemSourceConstants.ClaimOnly,
                    DeclaredEstimatedValueSnapshot = null,
                    DamageDescription = damageDescription,
                    RequestedItemAmount = input.RequestedItemAmount,
                    CreatedAt = now
                });
            }
        }

        return result;
    }

    private static List<CompensationClaimEvidence> BuildEvidenceEntities(
        IReadOnlyList<AddCompensationClaimEvidenceRequest>? inputs,
        long uploaderUserId,
        string uploaderRole,
        DateTimeOffset now)
    {
        if (inputs is null || inputs.Count == 0)
            return [];

        return inputs.Select(ev => ValidateAndCreateEvidence(ev, uploaderUserId, uploaderRole, now)).ToList();
    }

    private static CompensationClaimEvidence ValidateAndCreateEvidence(
        AddCompensationClaimEvidenceRequest input,
        long uploaderUserId,
        string uploaderRole,
        DateTimeOffset now)
    {
        var docType = input.DocumentType?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!CompensationEvidenceDocumentTypeConstants.All.Contains(docType))
            throw AppException.FromError(CompensationClaimErrors.InvalidDocumentType);

        var title = NormalizeRequiredText(input.Title, CompensationClaimRulesConstants.MaxTitleLength, CompensationClaimErrors.InvalidEvidenceTitle);
        var fileName = NormalizeRequiredText(input.FileName, CompensationClaimRulesConstants.MaxFileNameLength, CompensationClaimErrors.InvalidEvidenceFileName);
        var mimeType = NormalizeRequiredText(input.MimeType, CompensationClaimRulesConstants.MaxMimeTypeLength, CompensationClaimErrors.InvalidEvidenceMimeType);
        var objectUrl = ValidateRequiredSafeUrl(input.ObjectUrl);

        if (input.FileSizeBytes.HasValue && input.FileSizeBytes.Value <= 0)
            throw AppException.FromError(CompensationClaimErrors.InvalidEvidenceFileSize);

        var description = NormalizeOptionalText(input.Description, CompensationClaimRulesConstants.MaxNoteLength);
        var sha256 = NormalizeOptionalText(input.Sha256, CompensationClaimRulesConstants.MaxSha256Length);

        return new CompensationClaimEvidence
        {
            UploadedBy = uploaderUserId,
            UploadedByRole = uploaderRole,
            DocumentType = docType,
            Title = title,
            Description = description,
            FileName = fileName,
            MimeType = mimeType,
            FileSizeBytes = input.FileSizeBytes,
            ObjectUrl = objectUrl,
            Sha256 = sha256,
            CreatedAt = now
        };
    }

    private static string NormalizeRequiredText(string? raw, int maxLength, Domain.Common.Error error)
    {
        var trimmed = raw?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > maxLength)
            throw AppException.FromError(error);

        return trimmed;
    }

    private static string? NormalizeOptionalText(string? raw, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var trimmed = raw.Trim();
        if (trimmed.Length > maxLength)
            throw AppException.FromError(CompensationClaimErrors.NoteTooLong);

        return trimmed;
    }

    private static string NormalizeCurrency(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return CompensationClaimRulesConstants.DefaultCurrency;

        var normalized = raw.Trim().ToUpperInvariant();
        if (normalized.Length != CompensationClaimRulesConstants.CurrencyLength || !normalized.All(char.IsAsciiLetter))
            throw AppException.FromError(CompensationClaimErrors.InvalidCurrency);

        return normalized;
    }

    private static string ValidateRequiredSafeUrl(string? raw)
    {
        var trimmed = raw?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > CompensationClaimRulesConstants.MaxUrlLength)
            throw AppException.FromError(CompensationClaimErrors.InvalidEvidenceUrl);

        if (trimmed.Any(char.IsControl))
            throw AppException.FromError(CompensationClaimErrors.InvalidEvidenceUrl);

        if (trimmed.StartsWith('/') && !trimmed.StartsWith("//", StringComparison.Ordinal))
            return trimmed;

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) &&
            (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            return trimmed;
        }

        throw AppException.FromError(CompensationClaimErrors.InvalidEvidenceUrl);
    }

    private static string? NormalizeOptionalSafeUrl(string? raw) =>
        string.IsNullOrWhiteSpace(raw) ? null : ValidateRequiredSafeUrl(raw);

    private static string NormalizeInternalActorRole(string? actorRole, string fallback)
    {
        var trimmed = actorRole?.Trim();
        return string.IsNullOrEmpty(trimmed) ? fallback : trimmed;
    }

    private static AuditLog BuildAuditLog(
        CompensationClaim claim,
        long actorUserId,
        string actorRole,
        string action,
        string? oldStateJson,
        string newStateJson,
        DateTimeOffset occurredAt) =>
        new()
        {
            ActorUserId = actorUserId,
            ActorRole = actorRole,
            EntitySchema = AdminConstants.DefaultAuditSchema,
            EntityType = AuditEntityTypeConstants.CompensationClaim,
            EntityId = claim.Id.ToString(),
            Action = action,
            OldValues = oldStateJson,
            NewValues = newStateJson,
            RequestId = CompensationClaimRulesConstants.BuildAuditScopeKey(claim.Id, claim.AgreementId),
            OccurredAt = occurredAt
        };

    private static string SerializeClaimAuditState(CompensationClaim claim, object? extra = null) =>
        JsonSerializer.Serialize(new
        {
            claim.ClaimNo,
            claim.FacilityId,
            claim.AgreementId,
            claim.TicketId,
            claim.Status,
            claim.Currency,
            claim.RequestedAmount,
            claim.AssessedAmount,
            claim.OffsetProposedAmount,
            claim.OffsetAmount,
            claim.OffsetTargetInvoiceId,
            claim.OffsetConsentStatus,
            claim.OffsetConsentedAt,
            claim.OffsetConsentedBy,
            claim.CashPayoutAmount,
            claim.PayoutReference,
            claim.PayoutPaidAt,
            claim.PayoutRecordedBy,
            claim.ProofDocumentUrl,
            claim.LiabilityFinding,
            claim.RootCauseSummary,
            claim.IncidentReportSummary,
            claim.IncidentInspectionId,
            claim.FinalDecisionBy,
            claim.FinalDecisionRole,
            claim.FinalDecisionAt,
            claim.FinalDecisionNote,
            extra
        }, AuditJsonOptions);
}
