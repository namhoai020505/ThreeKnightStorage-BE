SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.columns
    WHERE object_id = OBJECT_ID(N'[core].[unit_transfer_requests]')
      AND name = N'support_ticket_id'
)
BEGIN
    ALTER TABLE [core].[unit_transfer_requests]
    ADD support_ticket_id bigint NULL;
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.foreign_keys
    WHERE name = N'FK_unit_transfer_requests_support_ticket'
)
BEGIN
    ALTER TABLE [core].[unit_transfer_requests]
    ADD CONSTRAINT FK_unit_transfer_requests_support_ticket
    FOREIGN KEY (support_ticket_id) REFERENCES [core].[support_tickets](id) ON DELETE NO ACTION;
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'[core].[unit_transfer_requests]')
      AND name = N'unit_transfer_requests_support_ticket_id_idx'
)
BEGIN
    CREATE INDEX unit_transfer_requests_support_ticket_id_idx
        ON [core].[unit_transfer_requests] (support_ticket_id)
        WHERE support_ticket_id IS NOT NULL;
END
GO
