using System;
using System.Collections.Generic;

namespace ThreeKnightStorage.Domain.Entities;

public partial class CompensationClaim
{
    public long Id { get; set; }

    public string ClaimNo { get; set; } = null!;

    public long FacilityId { get; set; }

    public long AgreementId { get; set; }

    public long CustomerId { get; set; }

    public long? TicketId { get; set; }

    public long? StorageUnitId { get; set; }

    public string Title { get; set; } = null!;

    public string IncidentDescription { get; set; } = null!;

    public DateTimeOffset? IncidentOccurredAt { get; set; }

    public string Status { get; set; } = null!;

    public string Currency { get; set; } = null!;

    // Strictly separated financial figures (NEVER auto-calculated, capped, or merged with refunds/charge proposals).
    public decimal? RequestedAmount { get; set; }

    public decimal? AssessedAmount { get; set; }

    public decimal? OffsetProposedAmount { get; set; }

    public decimal? OffsetAmount { get; set; }

    public long? OffsetTargetInvoiceId { get; set; }

    public string OffsetConsentStatus { get; set; } = null!;

    public DateTimeOffset? OffsetConsentedAt { get; set; }

    public long? OffsetConsentedBy { get; set; }

    public string? OffsetConsentNote { get; set; }

    public decimal? CashPayoutAmount { get; set; }

    public string? PayoutReference { get; set; }

    public DateTimeOffset? PayoutPaidAt { get; set; }

    public long? PayoutRecordedBy { get; set; }

    public string? ProofDocumentUrl { get; set; }

    // Staff field incident report metadata.
    public long? IncidentReportedBy { get; set; }

    public DateTimeOffset? IncidentReportedAt { get; set; }

    public DateTimeOffset? IncidentObservedAt { get; set; }

    public string? IncidentReportSummary { get; set; }

    public string? IncidentReportDetails { get; set; }

    public long? IncidentInspectionId { get; set; }

    // Manager cause verification & manual assessment metadata.
    public long? AssessedBy { get; set; }

    public DateTimeOffset? AssessedAt { get; set; }

    public string? RootCauseSummary { get; set; }

    public string? LiabilityFinding { get; set; }

    public string? AssessmentNotes { get; set; }

    // Role-neutral final decision fields (left unpopulated until decision gate blocker G3-AUTH-01 is resolved).
    public long? FinalDecisionBy { get; set; }

    public string? FinalDecisionRole { get; set; }

    public DateTimeOffset? FinalDecisionAt { get; set; }

    public string? FinalDecisionNote { get; set; }

    // Customer withdrawal metadata.
    public DateTimeOffset? WithdrawnAt { get; set; }

    public string? WithdrawReason { get; set; }

    // Immutable stored-items inventory snapshot captured at filing time (informational; unverified items do not block filing).
    public string StoredItemsSnapshotJson { get; set; } = "[]";

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public virtual Facility Facility { get; set; } = null!;

    public virtual RentalAgreement Agreement { get; set; } = null!;

    public virtual CustomerProfile Customer { get; set; } = null!;

    public virtual SupportTicket? Ticket { get; set; }

    public virtual StorageUnit? StorageUnit { get; set; }

    public virtual Invoice? OffsetTargetInvoice { get; set; }

    public virtual Inspection? IncidentInspection { get; set; }

    public virtual User? IncidentReportedByNavigation { get; set; }

    public virtual User? AssessedByNavigation { get; set; }

    public virtual User? OffsetConsentedByNavigation { get; set; }

    public virtual User? FinalDecisionByNavigation { get; set; }

    public virtual User? PayoutRecordedByNavigation { get; set; }

    public virtual ICollection<CompensationClaimItem> Items { get; set; } = new List<CompensationClaimItem>();

    public virtual ICollection<CompensationClaimEvidence> Evidences { get; set; } = new List<CompensationClaimEvidence>();
}
