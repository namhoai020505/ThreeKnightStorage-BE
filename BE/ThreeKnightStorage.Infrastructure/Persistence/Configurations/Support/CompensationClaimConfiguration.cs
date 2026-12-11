using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;

namespace ThreeKnightStorage.Infrastructure.Persistence.Configurations.Support;

public sealed class CompensationClaimConfiguration : IEntityTypeConfiguration<CompensationClaim>
{
    public void Configure(EntityTypeBuilder<CompensationClaim> entity)
    {
        entity.HasKey(e => e.Id);
        entity.ToTable("compensation_claims", "core", tb =>
        {
            tb.HasCheckConstraint(
                "CK_compensation_claims_status",
                "[status] IN ('submitted', 'evidence_gathering', 'under_assessment', 'awaiting_final_approval', 'escalated', 'approved', 'rejected', 'partially_settled', 'settled', 'withdrawn')");
            tb.HasCheckConstraint(
                "CK_compensation_claims_currency",
                "[currency] = upper([currency]) AND LEN([currency]) = 3");
            tb.HasCheckConstraint(
                "CK_compensation_claims_amounts_non_negative",
                "([requested_amount] IS NULL OR [requested_amount] >= 0) AND ([assessed_amount] IS NULL OR [assessed_amount] >= 0) AND ([offset_proposed_amount] IS NULL OR [offset_proposed_amount] > 0) AND ([offset_amount] IS NULL OR [offset_amount] >= 0) AND ([cash_payout_amount] IS NULL OR [cash_payout_amount] >= 0)");
            tb.HasCheckConstraint(
                "CK_compensation_claims_offset_consent_status",
                "[offset_consent_status] IN ('none', 'pending_customer_consent', 'consented', 'declined')");
            tb.HasCheckConstraint(
                "CK_compensation_claims_offset_requires_consent",
                "([offset_amount] IS NULL) OR ([offset_consent_status] = 'consented' AND [offset_consented_at] IS NOT NULL)");
            tb.HasCheckConstraint(
                "CK_compensation_claims_liability_finding",
                "[liability_finding] IS NULL OR [liability_finding] IN ('under_investigation', 'facility_fault', 'shared_fault', 'customer_fault', 'third_party_or_external', 'inconclusive')");
            tb.HasCheckConstraint(
                "CK_compensation_claims_snapshot_json",
                "ISJSON([stored_items_snapshot_json]) = 1");
        });

        entity.HasIndex(e => e.ClaimNo, "UX_compensation_claims_claim_no").IsUnique();
        entity.HasIndex(e => new { e.FacilityId, e.Status, e.CreatedAt }, "IX_compensation_claims_facility_status_created")
            .IsDescending(false, false, true);
        entity.HasIndex(e => new { e.CustomerId, e.CreatedAt }, "IX_compensation_claims_customer_created")
            .IsDescending(false, true);
        entity.HasIndex(e => new { e.AgreementId, e.CreatedAt }, "IX_compensation_claims_agreement_created")
            .IsDescending(false, true);
        entity.HasIndex(e => e.TicketId, "IX_compensation_claims_ticket_id")
            .HasFilter("[ticket_id] IS NOT NULL");
        entity.HasIndex(e => e.OffsetTargetInvoiceId, "IX_compensation_claims_offset_invoice_id")
            .HasFilter("[offset_target_invoice_id] IS NOT NULL");

        entity.Property(e => e.Id).HasColumnName("id");
        entity.Property(e => e.ClaimNo).HasMaxLength(40).HasColumnName("claim_no");
        entity.Property(e => e.FacilityId).HasColumnName("facility_id");
        entity.Property(e => e.AgreementId).HasColumnName("agreement_id");
        entity.Property(e => e.CustomerId).HasColumnName("customer_id");
        entity.Property(e => e.TicketId).HasColumnName("ticket_id");
        entity.Property(e => e.StorageUnitId).HasColumnName("storage_unit_id");
        entity.Property(e => e.Title).HasMaxLength(CompensationClaimRulesConstants.MaxTitleLength).HasColumnName("title");
        entity.Property(e => e.IncidentDescription).HasMaxLength(CompensationClaimRulesConstants.MaxDescriptionLength).HasColumnName("incident_description");
        entity.Property(e => e.IncidentOccurredAt).HasColumnName("incident_occurred_at");
        entity.Property(e => e.Status)
            .HasMaxLength(50)
            .HasDefaultValue(CompensationClaimStatusConstants.Submitted)
            .HasColumnName("status");
        entity.Property(e => e.Currency)
            .HasMaxLength(3)
            .IsFixedLength()
            .IsUnicode(false)
            .HasDefaultValue(CompensationClaimRulesConstants.DefaultCurrency)
            .HasColumnName("currency");

        entity.Property(e => e.RequestedAmount).HasColumnType("numeric(14, 2)").HasColumnName("requested_amount");
        entity.Property(e => e.AssessedAmount).HasColumnType("numeric(14, 2)").HasColumnName("assessed_amount");
        entity.Property(e => e.OffsetProposedAmount).HasColumnType("numeric(14, 2)").HasColumnName("offset_proposed_amount");
        entity.Property(e => e.OffsetAmount).HasColumnType("numeric(14, 2)").HasColumnName("offset_amount");
        entity.Property(e => e.OffsetTargetInvoiceId).HasColumnName("offset_target_invoice_id");
        entity.Property(e => e.OffsetConsentStatus)
            .HasMaxLength(40)
            .HasDefaultValue(CompensationOffsetConsentStatusConstants.None)
            .HasColumnName("offset_consent_status");
        entity.Property(e => e.OffsetConsentedAt).HasColumnName("offset_consented_at");
        entity.Property(e => e.OffsetConsentedBy).HasColumnName("offset_consented_by");
        entity.Property(e => e.OffsetConsentNote).HasMaxLength(CompensationClaimRulesConstants.MaxSummaryLength).HasColumnName("offset_consent_note");
        entity.Property(e => e.CashPayoutAmount).HasColumnType("numeric(14, 2)").HasColumnName("cash_payout_amount");
        entity.Property(e => e.PayoutReference).HasMaxLength(120).HasColumnName("payout_reference");
        entity.Property(e => e.PayoutPaidAt).HasColumnName("payout_paid_at");
        entity.Property(e => e.PayoutRecordedBy).HasColumnName("payout_recorded_by");
        entity.Property(e => e.ProofDocumentUrl).HasMaxLength(CompensationClaimRulesConstants.MaxUrlLength).HasColumnName("proof_document_url");

        entity.Property(e => e.IncidentReportedBy).HasColumnName("incident_reported_by");
        entity.Property(e => e.IncidentReportedAt).HasColumnName("incident_reported_at");
        entity.Property(e => e.IncidentObservedAt).HasColumnName("incident_observed_at");
        entity.Property(e => e.IncidentReportSummary).HasMaxLength(CompensationClaimRulesConstants.MaxSummaryLength).HasColumnName("incident_report_summary");
        entity.Property(e => e.IncidentReportDetails).HasMaxLength(CompensationClaimRulesConstants.MaxDescriptionLength).HasColumnName("incident_report_details");
        entity.Property(e => e.IncidentInspectionId).HasColumnName("incident_inspection_id");

        entity.Property(e => e.AssessedBy).HasColumnName("assessed_by");
        entity.Property(e => e.AssessedAt).HasColumnName("assessed_at");
        entity.Property(e => e.RootCauseSummary).HasMaxLength(CompensationClaimRulesConstants.MaxNoteLength).HasColumnName("root_cause_summary");
        entity.Property(e => e.LiabilityFinding).HasMaxLength(50).HasColumnName("liability_finding");
        entity.Property(e => e.AssessmentNotes).HasMaxLength(CompensationClaimRulesConstants.MaxDescriptionLength).HasColumnName("assessment_notes");

        entity.Property(e => e.FinalDecisionBy).HasColumnName("final_decision_by");
        entity.Property(e => e.FinalDecisionRole).HasMaxLength(60).HasColumnName("final_decision_role");
        entity.Property(e => e.FinalDecisionAt).HasColumnName("final_decision_at");
        entity.Property(e => e.FinalDecisionNote).HasMaxLength(CompensationClaimRulesConstants.MaxNoteLength).HasColumnName("final_decision_note");

        entity.Property(e => e.WithdrawnAt).HasColumnName("withdrawn_at");
        entity.Property(e => e.WithdrawReason).HasMaxLength(CompensationClaimRulesConstants.MaxSummaryLength).HasColumnName("withdraw_reason");

        entity.Property(e => e.StoredItemsSnapshotJson)
            .HasDefaultValue("[]")
            .HasColumnName("stored_items_snapshot_json");

        entity.Property(e => e.CreatedAt).HasDefaultValueSql("(sysutcdatetime())").HasColumnName("created_at");
        entity.Property(e => e.UpdatedAt).HasDefaultValueSql("(sysutcdatetime())").HasColumnName("updated_at");

        entity.HasOne(d => d.Facility)
            .WithMany()
            .HasForeignKey(d => d.FacilityId)
            .OnDelete(DeleteBehavior.NoAction);

        entity.HasOne(d => d.Agreement)
            .WithMany()
            .HasForeignKey(d => d.AgreementId)
            .OnDelete(DeleteBehavior.NoAction);

        entity.HasOne(d => d.Customer)
            .WithMany()
            .HasForeignKey(d => d.CustomerId)
            .OnDelete(DeleteBehavior.NoAction);

        entity.HasOne(d => d.Ticket)
            .WithMany()
            .HasForeignKey(d => d.TicketId)
            .OnDelete(DeleteBehavior.NoAction);

        entity.HasOne(d => d.StorageUnit)
            .WithMany()
            .HasForeignKey(d => d.StorageUnitId)
            .OnDelete(DeleteBehavior.NoAction);

        entity.HasOne(d => d.OffsetTargetInvoice)
            .WithMany()
            .HasForeignKey(d => d.OffsetTargetInvoiceId)
            .OnDelete(DeleteBehavior.NoAction);

        entity.HasOne(d => d.IncidentInspection)
            .WithMany()
            .HasForeignKey(d => d.IncidentInspectionId)
            .OnDelete(DeleteBehavior.NoAction);

        entity.HasOne(d => d.IncidentReportedByNavigation)
            .WithMany()
            .HasForeignKey(d => d.IncidentReportedBy)
            .OnDelete(DeleteBehavior.NoAction);

        entity.HasOne(d => d.AssessedByNavigation)
            .WithMany()
            .HasForeignKey(d => d.AssessedBy)
            .OnDelete(DeleteBehavior.NoAction);

        entity.HasOne(d => d.OffsetConsentedByNavigation)
            .WithMany()
            .HasForeignKey(d => d.OffsetConsentedBy)
            .OnDelete(DeleteBehavior.NoAction);

        entity.HasOne(d => d.FinalDecisionByNavigation)
            .WithMany()
            .HasForeignKey(d => d.FinalDecisionBy)
            .OnDelete(DeleteBehavior.NoAction);

        entity.HasOne(d => d.PayoutRecordedByNavigation)
            .WithMany()
            .HasForeignKey(d => d.PayoutRecordedBy)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
