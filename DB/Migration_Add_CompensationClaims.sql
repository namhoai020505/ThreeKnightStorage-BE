/* ============================================================================
   ThreeKnightStorage - Database Migration Script (Group 3: Compensation Claims)
   Idempotent migration creating dedicated tables separate from [core].[refunds]
   and [core].[ticket_charge_proposals]:
     - [core].[compensation_claims]
     - [core].[compensation_claim_items]
     - [core].[compensation_claim_evidences]

   Note: G3-AUTH-01 resolved with Option A (Separation of Duties):
   Facility Manager submits manual assessment (`awaiting_final_approval`),
   Business Operations Manager executes independent final decision & payout,
   and System Administrator retains read-only audit access.
   Financial amount caps/formulas (G3-POLICY-01) and final legal Clause 6
   (G3-LEGAL-01) remain open — all monetary amounts are manually entered.
============================================================================ */

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'[core].[compensation_claims]', N'U') IS NULL
BEGIN
    CREATE TABLE [core].[compensation_claims] (
        [id] bigint IDENTITY(1,1) PRIMARY KEY,
        [claim_no] nvarchar(40) NOT NULL,
        [facility_id] bigint NOT NULL REFERENCES [core].[facilities]([id]) ON DELETE NO ACTION,
        [agreement_id] bigint NOT NULL REFERENCES [core].[rental_agreements]([id]) ON DELETE NO ACTION,
        [customer_id] bigint NOT NULL REFERENCES [core].[customer_profiles]([user_id]) ON DELETE NO ACTION,
        [ticket_id] bigint NULL REFERENCES [core].[support_tickets]([id]) ON DELETE NO ACTION,
        [storage_unit_id] bigint NULL REFERENCES [core].[storage_units]([id]) ON DELETE NO ACTION,
        [title] nvarchar(200) NOT NULL,
        [incident_description] nvarchar(2000) NOT NULL,
        [incident_occurred_at] datetimeoffset(7) NULL,
        [status] nvarchar(50) NOT NULL DEFAULT N'submitted',
        [currency] char(3) NOT NULL DEFAULT 'VND',
        [requested_amount] numeric(14, 2) NULL,
        [assessed_amount] numeric(14, 2) NULL,
        [offset_proposed_amount] numeric(14, 2) NULL,
        [offset_amount] numeric(14, 2) NULL,
        [offset_target_invoice_id] bigint NULL REFERENCES [core].[invoices]([id]) ON DELETE NO ACTION,
        [offset_consent_status] nvarchar(40) NOT NULL DEFAULT N'none',
        [offset_consented_at] datetimeoffset(7) NULL,
        [offset_consented_by] bigint NULL REFERENCES [core].[users]([id]) ON DELETE NO ACTION,
        [offset_consent_note] nvarchar(500) NULL,
        [cash_payout_amount] numeric(14, 2) NULL,
        [payout_reference] nvarchar(120) NULL,
        [payout_paid_at] datetimeoffset(7) NULL,
        [payout_recorded_by] bigint NULL REFERENCES [core].[users]([id]) ON DELETE NO ACTION,
        [proof_document_url] nvarchar(500) NULL,
        [incident_reported_by] bigint NULL REFERENCES [core].[users]([id]) ON DELETE NO ACTION,
        [incident_reported_at] datetimeoffset(7) NULL,
        [incident_observed_at] datetimeoffset(7) NULL,
        [incident_report_summary] nvarchar(500) NULL,
        [incident_report_details] nvarchar(2000) NULL,
        [incident_inspection_id] bigint NULL REFERENCES [core].[inspections]([id]) ON DELETE NO ACTION,
        [assessed_by] bigint NULL REFERENCES [core].[users]([id]) ON DELETE NO ACTION,
        [assessed_at] datetimeoffset(7) NULL,
        [root_cause_summary] nvarchar(1000) NULL,
        [liability_finding] nvarchar(50) NULL,
        [assessment_notes] nvarchar(2000) NULL,
        [final_decision_by] bigint NULL REFERENCES [core].[users]([id]) ON DELETE NO ACTION,
        [final_decision_role] nvarchar(60) NULL,
        [final_decision_at] datetimeoffset(7) NULL,
        [final_decision_note] nvarchar(1000) NULL,
        [withdrawn_at] datetimeoffset(7) NULL,
        [withdraw_reason] nvarchar(500) NULL,
        [stored_items_snapshot_json] nvarchar(max) NOT NULL DEFAULT N'[]',
        [created_at] datetimeoffset(7) NOT NULL DEFAULT SYSUTCDATETIME(),
        [updated_at] datetimeoffset(7) NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT [CK_compensation_claims_status] CHECK ([status] IN (
            N'submitted', N'evidence_gathering', N'under_assessment', N'awaiting_final_approval',
            N'escalated', N'approved', N'rejected', N'partially_settled', N'settled', N'withdrawn'
        )),
        CONSTRAINT [CK_compensation_claims_currency] CHECK ([currency] = upper([currency]) AND LEN([currency]) = 3),
        CONSTRAINT [CK_compensation_claims_amounts_non_negative] CHECK (
            ([requested_amount] IS NULL OR [requested_amount] >= 0) AND
            ([assessed_amount] IS NULL OR [assessed_amount] >= 0) AND
            ([offset_proposed_amount] IS NULL OR [offset_proposed_amount] > 0) AND
            ([offset_amount] IS NULL OR [offset_amount] >= 0) AND
            ([cash_payout_amount] IS NULL OR [cash_payout_amount] >= 0)
        ),
        CONSTRAINT [CK_compensation_claims_offset_consent_status] CHECK ([offset_consent_status] IN (
            N'none', N'pending_customer_consent', N'consented', N'declined'
        )),
        CONSTRAINT [CK_compensation_claims_offset_requires_consent] CHECK (
            ([offset_amount] IS NULL) OR ([offset_consent_status] = N'consented' AND [offset_consented_at] IS NOT NULL)
        ),
        CONSTRAINT [CK_compensation_claims_liability_finding] CHECK (
            [liability_finding] IS NULL OR [liability_finding] IN (
                N'under_investigation', N'facility_fault', N'shared_fault',
                N'customer_fault', N'third_party_or_external', N'inconclusive'
            )
        ),
        CONSTRAINT [CK_compensation_claims_snapshot_json] CHECK (ISJSON([stored_items_snapshot_json]) = 1)
    );

    CREATE UNIQUE INDEX [UX_compensation_claims_claim_no]
        ON [core].[compensation_claims] ([claim_no]);

    CREATE INDEX [IX_compensation_claims_facility_status_created]
        ON [core].[compensation_claims] ([facility_id], [status], [created_at] DESC);

    CREATE INDEX [IX_compensation_claims_customer_created]
        ON [core].[compensation_claims] ([customer_id], [created_at] DESC);

    CREATE INDEX [IX_compensation_claims_agreement_created]
        ON [core].[compensation_claims] ([agreement_id], [created_at] DESC);

    CREATE INDEX [IX_compensation_claims_ticket_id]
        ON [core].[compensation_claims] ([ticket_id])
        WHERE [ticket_id] IS NOT NULL;

    CREATE INDEX [IX_compensation_claims_offset_invoice_id]
        ON [core].[compensation_claims] ([offset_target_invoice_id])
        WHERE [offset_target_invoice_id] IS NOT NULL;

    PRINT N'Created [core].[compensation_claims] successfully.';
END
ELSE
BEGIN
    PRINT N'[core].[compensation_claims] already exists. No changes applied.';
END
GO

IF OBJECT_ID(N'[core].[compensation_claim_items]', N'U') IS NULL
BEGIN
    CREATE TABLE [core].[compensation_claim_items] (
        [id] bigint IDENTITY(1,1) PRIMARY KEY,
        [claim_id] bigint NOT NULL REFERENCES [core].[compensation_claims]([id]) ON DELETE NO ACTION,
        [stored_item_id] bigint NULL REFERENCES [core].[stored_items]([id]) ON DELETE SET NULL,
        [item_source] nvarchar(30) NOT NULL,
        [item_name_snapshot] nvarchar(255) NOT NULL,
        [category_snapshot] nvarchar(100) NULL,
        [quantity_claimed] int NOT NULL DEFAULT 1,
        [verification_status_snapshot] nvarchar(50) NOT NULL DEFAULT N'unverified',
        [declaration_source_snapshot] nvarchar(50) NOT NULL DEFAULT N'customer_declared',
        [declared_estimated_value_snapshot] numeric(14, 2) NULL,
        [damage_description] nvarchar(1000) NULL,
        [requested_item_amount] numeric(14, 2) NULL,
        [created_at] datetimeoffset(7) NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT [CK_compensation_claim_items_source] CHECK ([item_source] IN (N'stored_item', N'claim_only')),
        CONSTRAINT [CK_compensation_claim_items_quantity] CHECK ([quantity_claimed] > 0),
        CONSTRAINT [CK_compensation_claim_items_verification_status] CHECK ([verification_status_snapshot] IN (N'unverified', N'verified')),
        CONSTRAINT [CK_compensation_claim_items_amounts] CHECK (
            ([declared_estimated_value_snapshot] IS NULL OR [declared_estimated_value_snapshot] >= 0) AND
            ([requested_item_amount] IS NULL OR [requested_item_amount] >= 0)
        )
    );

    CREATE INDEX [IX_compensation_claim_items_claim_id]
        ON [core].[compensation_claim_items] ([claim_id]);

    CREATE INDEX [IX_compensation_claim_items_stored_item_id]
        ON [core].[compensation_claim_items] ([stored_item_id])
        WHERE [stored_item_id] IS NOT NULL;

    PRINT N'Created [core].[compensation_claim_items] successfully.';
END
ELSE
BEGIN
    PRINT N'[core].[compensation_claim_items] already exists. No changes applied.';
END
GO

IF OBJECT_ID(N'[core].[compensation_claim_evidences]', N'U') IS NULL
BEGIN
    CREATE TABLE [core].[compensation_claim_evidences] (
        [id] bigint IDENTITY(1,1) PRIMARY KEY,
        [claim_id] bigint NOT NULL REFERENCES [core].[compensation_claims]([id]) ON DELETE NO ACTION,
        [uploaded_by] bigint NOT NULL REFERENCES [core].[users]([id]) ON DELETE NO ACTION,
        [uploaded_by_role] nvarchar(60) NOT NULL,
        [document_type] nvarchar(40) NOT NULL,
        [title] nvarchar(200) NOT NULL,
        [description] nvarchar(1000) NULL,
        [file_name] nvarchar(255) NOT NULL,
        [mime_type] nvarchar(120) NOT NULL,
        [file_size_bytes] bigint NULL,
        [object_url] nvarchar(500) NOT NULL,
        [sha256] nvarchar(128) NULL,
        [created_at] datetimeoffset(7) NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT [CK_compensation_claim_evidences_doc_type] CHECK ([document_type] IN (
            N'incident_report', N'photo', N'video', N'receipt', N'purchase_invoice',
            N'inspection_record', N'offset_consent_proof', N'payout_proof', N'other'
        )),
        CONSTRAINT [CK_compensation_claim_evidences_file_size] CHECK ([file_size_bytes] IS NULL OR [file_size_bytes] > 0),
        CONSTRAINT [CK_compensation_claim_evidences_non_empty] CHECK (
            LTRIM(RTRIM([title])) <> N'' AND
            LTRIM(RTRIM([file_name])) <> N'' AND
            LTRIM(RTRIM([mime_type])) <> N'' AND
            LTRIM(RTRIM([object_url])) <> N''
        )
    );

    CREATE INDEX [IX_compensation_claim_evidences_claim_created]
        ON [core].[compensation_claim_evidences] ([claim_id], [created_at]);

    CREATE INDEX [IX_compensation_claim_evidences_uploaded_by]
        ON [core].[compensation_claim_evidences] ([uploaded_by]);

    PRINT N'Created [core].[compensation_claim_evidences] successfully.';
END
ELSE
BEGIN
    PRINT N'[core].[compensation_claim_evidences] already exists. No changes applied.';
END
GO
