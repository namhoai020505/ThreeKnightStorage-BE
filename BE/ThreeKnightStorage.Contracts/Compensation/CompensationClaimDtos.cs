namespace ThreeKnightStorage.Contracts.Compensation;

public class CompensationClaimQueryParameters
{
    public long? FacilityId { get; set; }
    public long? AgreementId { get; set; }
    public long? TicketId { get; set; }
    public string? Status { get; set; }
    public string? OffsetConsentStatus { get; set; }
    public int PageNumber { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

public record CreateCompensationClaimItemInput(
    long? StoredItemId,
    string? ItemName,
    string? Category,
    int QuantityClaimed = 1,
    string? DamageDescription = null,
    decimal? RequestedItemAmount = null
);

public record AddCompensationClaimEvidenceRequest(
    string DocumentType,
    string Title,
    string FileName,
    string MimeType,
    string ObjectUrl,
    long? FileSizeBytes = null,
    string? Description = null,
    string? Sha256 = null
);

public record CreateCompensationClaimRequest(
    long AgreementId,
    string Title,
    string IncidentDescription,
    long? TicketId = null,
    long? StorageUnitId = null,
    DateTimeOffset? IncidentOccurredAt = null,
    decimal? RequestedAmount = null,
    string? Currency = null,
    IReadOnlyList<CreateCompensationClaimItemInput>? Items = null,
    IReadOnlyList<AddCompensationClaimEvidenceRequest>? Evidences = null
);

public record RecordStaffIncidentReportRequest(
    string Summary,
    string? Details = null,
    DateTimeOffset? ObservedAt = null,
    long? InspectionId = null,
    IReadOnlyList<AddCompensationClaimEvidenceRequest>? Evidences = null
);

public record AssessCompensationClaimRequest(
    string RootCauseSummary,
    string LiabilityFinding,
    string? AssessmentNotes = null,
    decimal? AssessedAmount = null,
    decimal? OffsetProposedAmount = null,
    long? OffsetTargetInvoiceId = null,
    bool ReadyForFinalApproval = false,
    string? ProofDocumentUrl = null
);

public record RespondCompensationOffsetConsentRequest(
    bool Consent,
    string? Note = null,
    string? ProofDocumentUrl = null,
    AddCompensationClaimEvidenceRequest? Evidence = null
);

public record WithdrawCompensationClaimRequest(
    string? Reason = null
);

public record FinalDecideCompensationClaimRequest(
    string Decision,
    string? Note = null
);

public record RecordCompensationPayoutRequest(
    decimal CashPayoutAmount,
    string? PayoutReference = null,
    DateTimeOffset? PaidAt = null,
    string? ProofDocumentUrl = null,
    bool MarkAsSettled = true,
    string? Note = null,
    AddCompensationClaimEvidenceRequest? Evidence = null
);

public record CompensationClaimItemDto(
    long Id,
    long ClaimId,
    long? StoredItemId,
    string ItemSource,
    string ItemNameSnapshot,
    string? CategorySnapshot,
    int QuantityClaimed,
    string VerificationStatusSnapshot,
    string DeclarationSourceSnapshot,
    decimal? DeclaredEstimatedValueSnapshot,
    string? DamageDescription,
    decimal? RequestedItemAmount,
    DateTimeOffset CreatedAt
);

public record CompensationClaimEvidenceDto(
    long Id,
    long ClaimId,
    long UploadedBy,
    string UploadedByRole,
    string? UploadedByName,
    string DocumentType,
    string Title,
    string? Description,
    string FileName,
    string MimeType,
    long? FileSizeBytes,
    string ObjectUrl,
    string? Sha256,
    DateTimeOffset CreatedAt
);

public record CompensationClaimAuditEntryDto(
    long AuditLogId,
    long ClaimId,
    string Action,
    long? ActorUserId,
    string? ActorRole,
    string? ActorName,
    string? OldValuesJson,
    string? NewValuesJson,
    DateTimeOffset OccurredAt
);

public record CompensationClaimSummaryDto(
    long Id,
    string ClaimNo,
    long FacilityId,
    string? FacilityName,
    long AgreementId,
    string? AgreementNo,
    long CustomerId,
    string? CustomerName,
    long? TicketId,
    string? TicketNo,
    long? StorageUnitId,
    string? UnitCode,
    string Title,
    string Status,
    string Currency,
    decimal? RequestedAmount,
    decimal? AssessedAmount,
    decimal? OffsetProposedAmount,
    decimal? OffsetAmount,
    string OffsetConsentStatus,
    decimal? CashPayoutAmount,
    string? LiabilityFinding,
    bool HasUnverifiedItems,
    int UnverifiedItemsCount,
    int ItemCount,
    int EvidenceCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt
);

public record CompensationClaimDetailDto(
    long Id,
    string ClaimNo,
    long FacilityId,
    string? FacilityName,
    long AgreementId,
    string? AgreementNo,
    long CustomerId,
    string? CustomerName,
    long? TicketId,
    string? TicketNo,
    long? StorageUnitId,
    string? UnitCode,
    string Title,
    string IncidentDescription,
    DateTimeOffset? IncidentOccurredAt,
    string Status,
    string Currency,
    decimal? RequestedAmount,
    decimal? AssessedAmount,
    decimal? OffsetProposedAmount,
    decimal? OffsetAmount,
    long? OffsetTargetInvoiceId,
    string? OffsetTargetInvoiceNo,
    string OffsetConsentStatus,
    DateTimeOffset? OffsetConsentedAt,
    long? OffsetConsentedBy,
    string? OffsetConsentNote,
    decimal? CashPayoutAmount,
    string? PayoutReference,
    DateTimeOffset? PayoutPaidAt,
    long? PayoutRecordedBy,
    string? ProofDocumentUrl,
    long? IncidentReportedBy,
    string? IncidentReportedByName,
    DateTimeOffset? IncidentReportedAt,
    DateTimeOffset? IncidentObservedAt,
    string? IncidentReportSummary,
    string? IncidentReportDetails,
    long? IncidentInspectionId,
    long? AssessedBy,
    string? AssessedByName,
    DateTimeOffset? AssessedAt,
    string? RootCauseSummary,
    string? LiabilityFinding,
    string? AssessmentNotes,
    long? FinalDecisionBy,
    string? FinalDecisionRole,
    DateTimeOffset? FinalDecisionAt,
    string? FinalDecisionNote,
    DateTimeOffset? WithdrawnAt,
    string? WithdrawReason,
    bool HasUnverifiedItems,
    int UnverifiedItemsCount,
    string StoredItemsSnapshotJson,
    IReadOnlyList<CompensationClaimItemDto> Items,
    IReadOnlyList<CompensationClaimEvidenceDto> Evidences,
    IReadOnlyList<CompensationClaimAuditEntryDto> AuditTrail,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt
);
