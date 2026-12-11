-- =============================================================================
-- Migration: Restore Business Operations Manager (Role 5) in [core].[roles]
-- Aligns RBAC with SWP391 5-role specification:
--   1. storage_customer
--   2. facility_staff
--   3. facility_manager
--   4. system_administrator
--   5. business_operations_manager
-- Idempotent & safe to re-run on LocalDB / SQL Server.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

USE [ThreeKnightStorage];
GO

-- 1. Drop any existing CHECK constraint on [core].[roles].[code] and recreate with all 5 canonical roles
DECLARE @DropSql NVARCHAR(MAX) = N'';
SELECT @DropSql += N'ALTER TABLE [core].[roles] DROP CONSTRAINT [' + cc.name + N'];' + CHAR(10)
FROM sys.check_constraints cc
INNER JOIN sys.tables t ON cc.parent_object_id = t.object_id
INNER JOIN sys.schemas s ON t.schema_id = s.schema_id
WHERE s.name = N'core'
  AND t.name = N'roles'
  AND cc.definition LIKE N'%system_administrator%';

IF LEN(@DropSql) > 0
BEGIN
    EXEC sp_executesql @DropSql;
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.check_constraints cc
    INNER JOIN sys.tables t ON cc.parent_object_id = t.object_id
    INNER JOIN sys.schemas s ON t.schema_id = s.schema_id
    WHERE s.name = N'core' AND t.name = N'roles' AND cc.name = N'CK_roles_code'
)
BEGIN
    ALTER TABLE [core].[roles]
    ADD CONSTRAINT [CK_roles_code] CHECK ([code] IN (
        'storage_customer',
        'facility_staff',
        'facility_manager',
        'business_operations_manager',
        'system_administrator'
    ));
END
GO

-- 2. Ensure business_operations_manager role row exists
IF NOT EXISTS (SELECT 1 FROM [core].[roles] WHERE [code] = 'business_operations_manager')
BEGIN
    INSERT INTO [core].[roles] ([code], [display_name], [description])
    VALUES (
        'business_operations_manager',
        'Business Operations Manager',
        'System-wide facilities, rental policies, price ranges, fees, promotions and reports'
    );
END
GO

-- 3. Ensure demo Business Operations Manager account exists (operations@gmail.com / password: "1")
DECLARE @OpsRoleId SMALLINT = (SELECT TOP 1 [id] FROM [core].[roles] WHERE [code] = 'business_operations_manager');
DECLARE @DemoPasswordHash NVARCHAR(255) = N'$2a$11$HWcRgUvFaROkssbvAG.1COvFAbaL1dHcF0tCNYHP5B3vyCsdSGZ0O';

IF @OpsRoleId IS NOT NULL
BEGIN
    IF NOT EXISTS (SELECT 1 FROM [core].[users] WHERE [email] = 'operations@gmail.com')
    BEGIN
        INSERT INTO [core].[users] ([email], [phone_number], [password_hash], [status], [created_at], [updated_at])
        VALUES ('operations@gmail.com', '0909000005', @DemoPasswordHash, 'active', SYSUTCDATETIME(), SYSUTCDATETIME());
    END

    DECLARE @OpsUserId BIGINT = (SELECT TOP 1 [id] FROM [core].[users] WHERE [email] = 'operations@gmail.com');
    IF @OpsUserId IS NOT NULL
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM [core].[user_roles] WHERE [user_id] = @OpsUserId AND [role_id] = @OpsRoleId)
        BEGIN
            INSERT INTO [core].[user_roles] ([user_id], [role_id]) VALUES (@OpsUserId, @OpsRoleId);
        END

        IF NOT EXISTS (SELECT 1 FROM [core].[employee_profiles] WHERE [user_id] = @OpsUserId)
        BEGIN
            INSERT INTO [core].[employee_profiles] ([user_id], [employee_code], [full_name], [hire_date], [employment_status], [created_at], [updated_at])
            VALUES (@OpsUserId, 'OPS-001', N'Nguyễn Văn Vận Hành', '2026-01-01', 'active', SYSUTCDATETIME(), SYSUTCDATETIME());
        END
    END
END
GO

-- Verification
SELECT [id], [code], [display_name] FROM [core].[roles] ORDER BY [id];
GO
