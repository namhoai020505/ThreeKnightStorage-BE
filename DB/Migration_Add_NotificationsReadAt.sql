SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- Idempotent migration adding read_at tracking column & ESR unread filtered index to [core].[notifications]
IF OBJECT_ID(N'[core].[notifications]', N'U') IS NOT NULL
   AND COL_LENGTH(N'core.notifications', N'read_at') IS NULL
BEGIN
    ALTER TABLE [core].[notifications]
        ADD [read_at] datetimeoffset(7) NULL;
END;
GO

IF OBJECT_ID(N'[core].[notifications]', N'U') IS NOT NULL
   AND COL_LENGTH(N'core.notifications', N'read_at') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1
       FROM sys.indexes
       WHERE name = N'notifications_user_unread_idx'
         AND object_id = OBJECT_ID(N'[core].[notifications]')
   )
BEGIN
    CREATE INDEX [notifications_user_unread_idx]
        ON [core].[notifications]([user_id], [created_at] DESC)
        WHERE [read_at] IS NULL;
END;
GO
