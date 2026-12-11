/* ============================================================================
   ThreeKnightStorage - Database Migration Script (Group 5: Staff Shift Swap)
   Idempotent migration creating [core].[shift_swap_requests].
============================================================================ */

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'[core].[shift_swap_requests]', N'U') IS NULL
BEGIN
    CREATE TABLE [core].[shift_swap_requests] (
        [id] bigint IDENTITY(1,1) PRIMARY KEY,
        [facility_id] bigint NOT NULL REFERENCES [core].[facilities]([id]) ON DELETE NO ACTION,
        [requester_employee_id] bigint NOT NULL REFERENCES [core].[employee_profiles]([user_id]) ON DELETE NO ACTION,
        [requester_shift_id] bigint NOT NULL REFERENCES [core].[staff_shifts]([id]) ON DELETE NO ACTION,
        [target_employee_id] bigint NOT NULL REFERENCES [core].[employee_profiles]([user_id]) ON DELETE NO ACTION,
        [target_shift_id] bigint NOT NULL REFERENCES [core].[staff_shifts]([id]) ON DELETE NO ACTION,
        [status] nvarchar(50) NOT NULL DEFAULT N'pending_peer',
        [reason] nvarchar(500) NULL,
        [peer_responded_at] datetimeoffset(7) NULL,
        [peer_response_note] nvarchar(500) NULL,
        [manager_reviewed_by] bigint NULL REFERENCES [core].[users]([id]) ON DELETE NO ACTION,
        [manager_reviewed_at] datetimeoffset(7) NULL,
        [manager_decision_note] nvarchar(500) NULL,
        [created_at] datetimeoffset(7) NOT NULL DEFAULT SYSUTCDATETIME(),
        [updated_at] datetimeoffset(7) NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT [CK_shift_swap_requests_status] CHECK ([status] IN (
            N'pending_peer', N'peer_accepted', N'peer_rejected',
            N'manager_approved', N'manager_rejected', N'cancelled'
        )),
        CONSTRAINT [CK_shift_swap_requests_distinct_employees] CHECK ([requester_employee_id] <> [target_employee_id]),
        CONSTRAINT [CK_shift_swap_requests_distinct_shifts] CHECK ([requester_shift_id] <> [target_shift_id])
    );

    CREATE INDEX [shift_swap_requests_facility_status_idx]
        ON [core].[shift_swap_requests] ([facility_id], [status], [created_at] DESC);

    CREATE INDEX [shift_swap_requests_requester_status_idx]
        ON [core].[shift_swap_requests] ([requester_employee_id], [status]);

    CREATE INDEX [shift_swap_requests_target_status_idx]
        ON [core].[shift_swap_requests] ([target_employee_id], [status]);

    PRINT N'Created [core].[shift_swap_requests] successfully.';
END
ELSE
BEGIN
    PRINT N'[core].[shift_swap_requests] already exists. No changes applied.';
END
GO
