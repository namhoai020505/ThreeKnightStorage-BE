/* ============================================================================
   ThreeKnightStorage - Database Migration Script
   Idempotently expands [core].[policy_versions].[policy_type] CHECK constraint
   to support 'unit_return', 'fee_waiver', and 'transfer' (used by Business
   Operations Manager policy publishing & dynamic transfer limits config).
============================================================================ */

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'[core].[policy_versions]', N'U') IS NOT NULL
BEGIN
    DECLARE @ConstraintName sysname;
    DECLARE @DropSql nvarchar(max);

    DECLARE ck_cursor CURSOR LOCAL FAST_FORWARD FOR
        SELECT cc.name
        FROM sys.check_constraints cc
        INNER JOIN sys.columns c
            ON cc.parent_object_id = c.object_id
           AND cc.parent_column_id = c.column_id
        WHERE cc.parent_object_id = OBJECT_ID(N'[core].[policy_versions]')
          AND c.name = N'policy_type';

    OPEN ck_cursor;
    FETCH NEXT FROM ck_cursor INTO @ConstraintName;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        SET @DropSql = N'ALTER TABLE [core].[policy_versions] DROP CONSTRAINT ' + QUOTENAME(@ConstraintName) + N';';
        EXEC sp_executesql @DropSql;
        FETCH NEXT FROM ck_cursor INTO @ConstraintName;
    END
    CLOSE ck_cursor;
    DEALLOCATE ck_cursor;

    IF OBJECT_ID(N'[core].[CK_policy_versions_policy_type]', N'C') IS NOT NULL
    BEGIN
        ALTER TABLE [core].[policy_versions] DROP CONSTRAINT [CK_policy_versions_policy_type];
    END

    ALTER TABLE [core].[policy_versions]
        ADD CONSTRAINT [CK_policy_versions_policy_type]
        CHECK ([policy_type] IN (
            N'rental_terms', N'deposit', N'cancellation', N'renewal', N'move_out', N'overdue',
            N'unit_return', N'fee_waiver', N'transfer'
        ));

    PRINT N'Updated [core].[policy_versions] CHECK constraint [CK_policy_versions_policy_type] successfully.';
END
ELSE
BEGIN
    PRINT N'[core].[policy_versions] not found. No changes applied.';
END
GO
