/* ============================================================================
   ThreeKnightStorage - Database Migration Script
   1. Removes legacy corporate price-range validation trigger
      [core].[trg_facility_rates_validate_price_range] on [core].[facility_rates]
      so Business Operations Manager sets facility rates directly per unit type
      without price_ranges constraints. (Legacy table [core].[price_ranges] is
      preserved untouched for historical/audit backward compatibility.)
   2. Creates [core].[facility_rate_change_requests] + ESR indexes so Facility
      Managers submit rate change proposals with detailed reasons for Business
      Operations Manager review and approval.
   Idempotent: safe to run multiple times on existing SQL Server databases.
============================================================================ */

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'[core].[trg_facility_rates_validate_price_range]', N'TR') IS NOT NULL
BEGIN
    DROP TRIGGER [core].[trg_facility_rates_validate_price_range];
    PRINT N'Dropped legacy trigger [core].[trg_facility_rates_validate_price_range].';
END
ELSE
BEGIN
    PRINT N'Trigger [core].[trg_facility_rates_validate_price_range] already absent.';
END
GO

IF OBJECT_ID(N'[core].[facility_rate_change_requests]', N'U') IS NULL
BEGIN
    CREATE TABLE [core].[facility_rate_change_requests] (
        [id] bigint IDENTITY(1,1) PRIMARY KEY,
        [facility_id] bigint NOT NULL REFERENCES [core].[facilities]([id]) ON DELETE NO ACTION,
        [unit_type_id] bigint NOT NULL REFERENCES [core].[unit_types]([id]) ON DELETE NO ACTION,
        [target_rate_id] bigint NULL REFERENCES [core].[facility_rates]([id]) ON DELETE NO ACTION,
        [current_monthly_rate] numeric(14, 2) NULL,
        [current_deposit_amount] numeric(14, 2) NULL,
        [current_booking_fee] numeric(14, 2) NULL,
        [proposed_monthly_rate] numeric(14, 2) NOT NULL,
        [proposed_deposit_amount] numeric(14, 2) NOT NULL,
        [proposed_booking_fee] numeric(14, 2) NOT NULL DEFAULT 0,
        [valid_from] date NOT NULL,
        [valid_to] date NULL,
        [reason] nvarchar(1000) NOT NULL,
        [status] nvarchar(32) NOT NULL DEFAULT N'pending',
        [requested_by] bigint NOT NULL REFERENCES [core].[users]([id]) ON DELETE NO ACTION,
        [reviewed_by] bigint NULL REFERENCES [core].[users]([id]) ON DELETE NO ACTION,
        [reviewed_at] datetimeoffset(7) NULL,
        [review_note] nvarchar(1000) NULL,
        [applied_rate_id] bigint NULL REFERENCES [core].[facility_rates]([id]) ON DELETE NO ACTION,
        [created_at] datetimeoffset(7) NOT NULL DEFAULT SYSUTCDATETIME(),
        [updated_at] datetimeoffset(7) NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT [CK_facility_rate_change_requests_status] CHECK ([status] IN (
            N'pending', N'approved', N'rejected', N'cancelled'
        )),
        CONSTRAINT [CK_facility_rate_change_requests_amounts] CHECK (
            [proposed_monthly_rate] >= 0 AND [proposed_deposit_amount] >= 0 AND [proposed_booking_fee] >= 0
        ),
        CONSTRAINT [CK_facility_rate_change_requests_dates] CHECK (
            [valid_to] IS NULL OR [valid_to] > [valid_from]
        )
    );

    CREATE INDEX [facility_rate_change_requests_facility_status_idx]
        ON [core].[facility_rate_change_requests] ([facility_id], [status], [created_at] DESC);

    CREATE INDEX [facility_rate_change_requests_status_created_idx]
        ON [core].[facility_rate_change_requests] ([status], [created_at] DESC);

    CREATE UNIQUE INDEX [UX_facility_rate_change_requests_pending_unit_type]
        ON [core].[facility_rate_change_requests] ([facility_id], [unit_type_id])
        WHERE ([status] = N'pending');

    PRINT N'Created [core].[facility_rate_change_requests] successfully.';
END
ELSE
BEGIN
    PRINT N'[core].[facility_rate_change_requests] already exists. No changes applied.';
END
GO
