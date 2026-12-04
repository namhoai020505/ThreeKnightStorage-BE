SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- Idempotent migration for Group 1 transfer processing fee (G1-FEE-01) & old-unit cleaning fee snapshot structure (G1-FEE-02)
IF OBJECT_ID(N'[core].[fee_rules]', N'U') IS NOT NULL
BEGIN
    DECLARE @ConstraintName sysname;
    SELECT @ConstraintName = cc.name
    FROM sys.check_constraints cc
    JOIN sys.columns c
      ON cc.parent_object_id = c.object_id
     AND cc.parent_column_id = c.column_id
    WHERE cc.parent_object_id = OBJECT_ID(N'[core].[fee_rules]')
      AND c.name = N'fee_type';

    IF @ConstraintName IS NOT NULL
    BEGIN
        EXEC(N'ALTER TABLE [core].[fee_rules] DROP CONSTRAINT [' + @ConstraintName + N']');
    END;

    IF NOT EXISTS (
        SELECT 1 FROM sys.check_constraints
        WHERE parent_object_id = OBJECT_ID(N'[core].[fee_rules]')
          AND name = N'CK_fee_rules_fee_type'
    )
    BEGIN
        ALTER TABLE [core].[fee_rules]
            ADD CONSTRAINT [CK_fee_rules_fee_type]
            CHECK ([fee_type] IN (
                N'late_fee', N'damage_fee', N'lost_key_fee', N'maintenance_fee',
                N'booking', N'booking_fee', N'tax', N'vat_tax',
                N'transfer_processing_fee', N'cleaning_fee', N'other'
            ));
    END;

    IF NOT EXISTS (
        SELECT 1 FROM [core].[fee_rules]
        WHERE [facility_id] IS NULL
          AND [code] = N'CROSS_FACILITY_PROCESSING_FEE'
    )
    BEGIN
        INSERT INTO [core].[fee_rules] (
            [facility_id], [code], [fee_type], [calculation_method], [amount],
            [grace_days], [conditions], [valid_from], [valid_to], [is_active]
        )
        VALUES (
            NULL, N'CROSS_FACILITY_PROCESSING_FEE', N'transfer_processing_fee', N'flat', 150000.00,
            0, N'{"scope":"cross_facility","reason":"Initial default cross-facility transfer processing fee policy"}',
            CONVERT(date, '2026-01-01', 23), NULL, 1
        );
    END;

    -- Option 3 (Hybrid): Dry unit types default to 0 VND (broom-swept); cold/seafood/warm/climate unit types have fixed cleaning fee
    DECLARE @CleaningSeeds TABLE (
        [unit_type_code] nvarchar(50) NOT NULL,
        [amount] decimal(18, 2) NOT NULL,
        [reason] nvarchar(255) NOT NULL
    );
    INSERT INTO @CleaningSeeds ([unit_type_code], [amount], [reason])
    VALUES
        (N'S-DRY',      0.00,      N'Option 3 Hybrid: kho do kho nho mien phi ve sinh co ban (broom-swept)'),
        (N'M-DRY',      0.00,      N'Option 3 Hybrid: kho do kho vua mien phi ve sinh co ban (broom-swept)'),
        (N'MINI-DRY',   0.00,      N'Option 3 Hybrid: tu khoa kho mini mien phi ve sinh co ban (broom-swept)'),
        (N'M-SEAFOOD',  150000.00, N'Option 3 Hybrid: phi ve sinh khu mui kho thuy hai san 6m2'),
        (N'L-WARM',     120000.00, N'Option 3 Hybrid: phi ve sinh bao duong kho suoi 10m2'),
        (N'XL-CLIMATE', 150000.00, N'Option 3 Hybrid: phi ve sinh kho kiem soat khi hau 16m2'),
        (N'S-SEAFOOD',  100000.00, N'Option 3 Hybrid: phi ve sinh khu mui kho lanh thuy hai san 3m2'),
        (N'M-WARM',     100000.00, N'Option 3 Hybrid: phi ve sinh kho suoi vua 6m2');

    INSERT INTO [core].[fee_rules] (
        [facility_id], [code], [fee_type], [calculation_method], [amount],
        [grace_days], [conditions], [valid_from], [valid_to], [is_active]
    )
    SELECT
        NULL,
        N'OLD_UNIT_CLEANING_UT_' + CAST(ut.[id] AS nvarchar(20)),
        N'cleaning_fee',
        N'flat',
        s.[amount],
        0,
        N'{"scope":"old_unit_cleaning","unit_type_id":' + CAST(ut.[id] AS nvarchar(20)) + N',"reason":"' + s.[reason] + N'"}',
        CONVERT(date, '2026-01-01', 23),
        NULL,
        1
    FROM @CleaningSeeds s
    JOIN [core].[unit_types] ut ON UPPER(ut.[code]) = s.[unit_type_code]
    WHERE NOT EXISTS (
        SELECT 1 FROM [core].[fee_rules] f
        WHERE f.[facility_id] IS NULL
          AND f.[code] = N'OLD_UNIT_CLEANING_UT_' + CAST(ut.[id] AS nvarchar(20))
    );
END;
GO

IF OBJECT_ID(N'[core].[policy_versions]', N'U') IS NOT NULL
BEGIN
    UPDATE [core].[policy_versions]
    SET [content] = N'{"minimum_months":1,"billing_cycle":"monthly","basic_cleaning_included":false}'
    WHERE [policy_type] = N'rental_terms'
      AND [version] = N'2026.1'
      AND [content] NOT LIKE N'%basic_cleaning_included%';
END;
GO

IF OBJECT_ID(N'[core].[unit_transfer_requests]', N'U') IS NOT NULL
BEGIN
    IF COL_LENGTH(N'core.unit_transfer_requests', N'processing_fee') IS NULL
    BEGIN
        ALTER TABLE [core].[unit_transfer_requests]
            ADD [processing_fee] decimal(18, 2) NOT NULL CONSTRAINT [DF_unit_transfer_requests_processing_fee] DEFAULT 0;
    END;

    IF COL_LENGTH(N'core.unit_transfer_requests', N'processing_fee_rule_id') IS NULL
    BEGIN
        ALTER TABLE [core].[unit_transfer_requests]
            ADD [processing_fee_rule_id] bigint NULL;
    END;

    IF COL_LENGTH(N'core.unit_transfer_requests', N'cleaning_fee_rule_id') IS NULL
    BEGIN
        ALTER TABLE [core].[unit_transfer_requests]
            ADD [cleaning_fee_rule_id] bigint NULL;
    END;

    IF COL_LENGTH(N'core.unit_transfer_requests', N'applied_policy_version_id') IS NULL
    BEGIN
        ALTER TABLE [core].[unit_transfer_requests]
            ADD [applied_policy_version_id] bigint NULL;
    END;

    IF COL_LENGTH(N'core.unit_transfer_requests', N'fee_snapshot_json') IS NULL
    BEGIN
        ALTER TABLE [core].[unit_transfer_requests]
            ADD [fee_snapshot_json] nvarchar(max) NOT NULL CONSTRAINT [DF_unit_transfer_requests_fee_snapshot_json] DEFAULT N'{}';
    END;

    IF NOT EXISTS (
        SELECT 1 FROM sys.check_constraints
        WHERE parent_object_id = OBJECT_ID(N'[core].[unit_transfer_requests]')
          AND name = N'CK_unit_transfer_requests_fee_snapshot_json'
    )
    BEGIN
        ALTER TABLE [core].[unit_transfer_requests]
            ADD CONSTRAINT [CK_unit_transfer_requests_fee_snapshot_json]
            CHECK (ISJSON([fee_snapshot_json]) = 1);
    END;

    IF COL_LENGTH(N'core.unit_transfer_requests', N'customer_accepted_at') IS NULL
    BEGIN
        ALTER TABLE [core].[unit_transfer_requests]
            ADD [customer_accepted_at] datetimeoffset(7) NULL;
    END;

    IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_unit_transfer_requests_processing_fee_rule')
    BEGIN
        ALTER TABLE [core].[unit_transfer_requests]
            ADD CONSTRAINT [FK_unit_transfer_requests_processing_fee_rule]
            FOREIGN KEY ([processing_fee_rule_id]) REFERENCES [core].[fee_rules]([id]) ON DELETE NO ACTION;
    END;

    IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_unit_transfer_requests_cleaning_fee_rule')
    BEGIN
        ALTER TABLE [core].[unit_transfer_requests]
            ADD CONSTRAINT [FK_unit_transfer_requests_cleaning_fee_rule]
            FOREIGN KEY ([cleaning_fee_rule_id]) REFERENCES [core].[fee_rules]([id]) ON DELETE NO ACTION;
    END;

    IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_unit_transfer_requests_applied_policy_version')
    BEGIN
        ALTER TABLE [core].[unit_transfer_requests]
            ADD CONSTRAINT [FK_unit_transfer_requests_applied_policy_version]
            FOREIGN KEY ([applied_policy_version_id]) REFERENCES [core].[policy_versions]([id]) ON DELETE NO ACTION;
    END;

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'unit_transfer_requests_processing_fee_rule_id_idx' AND object_id = OBJECT_ID(N'[core].[unit_transfer_requests]'))
    BEGIN
        CREATE INDEX [unit_transfer_requests_processing_fee_rule_id_idx]
            ON [core].[unit_transfer_requests]([processing_fee_rule_id]) WHERE [processing_fee_rule_id] IS NOT NULL;
    END;

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'unit_transfer_requests_cleaning_fee_rule_id_idx' AND object_id = OBJECT_ID(N'[core].[unit_transfer_requests]'))
    BEGIN
        CREATE INDEX [unit_transfer_requests_cleaning_fee_rule_id_idx]
            ON [core].[unit_transfer_requests]([cleaning_fee_rule_id]) WHERE [cleaning_fee_rule_id] IS NOT NULL;
    END;

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'unit_transfer_requests_applied_policy_version_id_idx' AND object_id = OBJECT_ID(N'[core].[unit_transfer_requests]'))
    BEGIN
        CREATE INDEX [unit_transfer_requests_applied_policy_version_id_idx]
            ON [core].[unit_transfer_requests]([applied_policy_version_id]) WHERE [applied_policy_version_id] IS NOT NULL;
    END;
END;
GO
