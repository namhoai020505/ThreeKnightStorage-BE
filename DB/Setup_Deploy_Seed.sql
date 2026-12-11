-- ======================================================================================
-- SCRIPT RESET & SEED DATA CHUẨN CHO DATABASE DEPLOY (ThreeKnightStorage)
-- Chạy được trực tiếp trên Somee SQL Server (SSMS) mà không cần quyền DROP DATABASE server-level.
-- 
-- Bao gồm:
-- 1. Hai cơ sở: Thủ Đức (ID=1) & Cầu Giấy (ID=2/6)
-- 2. Đúng 20 ô kho mỗi cơ sở (A-101..A-110, B-101..B-110)
-- 3. 8 loại kho với biểu giá test từ 1.000đ - 2.000đ; giá 100đ / m2 cho mỗi ô kho
-- 4. Đầy đủ 5 role & 7 tài khoản mẫu (TẤT CẢ MẬT KHẨU ĐỀU LÀ 1):
--    - admin@gmail.com       (System Administrator — quản trị user, role, audit)
--    - operations@gmail.com  (Business Operations Manager — quản lý vận hành & tài chính toàn hệ thống)
--    - manager@gmail.com     (Facility Manager — cơ sở Thủ Đức)
--    - manager1@gmail.com    (Facility Manager — cơ sở Cầu Giấy)
--    - staff@gmail.com       (Facility Staff — cơ sở Thủ Đức, đã check-in ca trực hôm nay)
--    - staff1@gmail.com      (Facility Staff — cơ sở Cầu Giấy, đã check-in ca trực hôm nay)
--    - customer@gmail.com    (Storage Customer — có ô kho A-101 trễ hạn 1 ngày chưa thanh toán)
-- 5. Đồng bộ sẵn pricing_configs, storage_categories, policy_versions (basic_cleaning_included),
--    fee_rules (phí xử lý chuyển cơ sở & vệ sinh kho cũ), access_points & ca trực demo.
-- ======================================================================================

USE [ThreeKnightStorage];
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;

BEGIN TRY
    BEGIN TRANSACTION;

    PRINT N'>>> 1. Vô hiệu hóa constraints và triggers để làm sạch dữ liệu...';
    EXEC sp_msforeachtable 'ALTER TABLE ? NOCHECK CONSTRAINT ALL';
    EXEC sp_msforeachtable 'ALTER TABLE ? DISABLE TRIGGER ALL';

    PRINT N'>>> 2. Xóa sạch dữ liệu giao dịch cũ...';
    IF OBJECT_ID(N'[core].[compensation_claim_evidences]', N'U') IS NOT NULL
        DELETE FROM [core].[compensation_claim_evidences];
    IF OBJECT_ID(N'[core].[compensation_claim_items]', N'U') IS NOT NULL
        DELETE FROM [core].[compensation_claim_items];
    IF OBJECT_ID(N'[core].[compensation_claims]', N'U') IS NOT NULL
        DELETE FROM [core].[compensation_claims];
    IF OBJECT_ID(N'[core].[shift_swap_requests]', N'U') IS NOT NULL
        DELETE FROM [core].[shift_swap_requests];

    DELETE FROM [core].[ticket_messages];
    DELETE FROM [core].[ticket_attachments];
    DELETE FROM [core].[ticket_assignments];
    DELETE FROM [core].[ticket_charge_approvals];
    DELETE FROM [core].[ticket_charge_proposals];
    DELETE FROM [core].[staff_tasks];
    DELETE FROM [core].[service_ratings];
    DELETE FROM [core].[maintenance_work_orders];
    DELETE FROM [core].[support_tickets];

    DELETE FROM [core].[delinquency_actions];
    DELETE FROM [core].[delinquency_cases];

    DELETE FROM [core].[refund_approvals];
    DELETE FROM [core].[refunds];
    DELETE FROM [core].[payment_allocations];
    DELETE FROM [core].[payments];
    DELETE FROM [core].[invoice_lines];
    DELETE FROM [core].[invoices];
    DELETE FROM [core].[promotion_redemptions];

    DELETE FROM [core].[handover_records];
    DELETE FROM [core].[inspection_items];
    DELETE FROM [core].[inspections];

    DELETE FROM [core].[access_events];
    DELETE FROM [core].[access_credentials];
    DELETE FROM [core].[authorized_access_members];
    DELETE FROM [core].[stored_items];

    DELETE FROM [core].[appointments];
    DELETE FROM [core].[identity_verifications];
    DELETE FROM [core].[move_out_requests];
    DELETE FROM [core].[unit_transfer_requests];
    DELETE FROM [core].[rental_renewals];
    DELETE FROM [core].[unit_allocations];
    DELETE FROM [core].[rental_agreements];
    DELETE FROM [core].[reservations];

    DELETE FROM [core].[notifications];
    DELETE FROM [core].[integration_events];
    DELETE FROM [core].[unit_status_history];

    PRINT N'>>> 3. Chuẩn hóa 2 cơ sở: Thủ Đức & Cầu Giấy...';
    DECLARE @FacTD BIGINT = (SELECT TOP 1 id FROM [core].[facilities] WHERE [code] = 'HCM-TD' OR [name] LIKE N'%Thủ Đức%');
    IF @FacTD IS NULL SET @FacTD = 1;

    DECLARE @FacCG BIGINT = (SELECT TOP 1 id FROM [core].[facilities] WHERE [code] = 'HN-CG' OR [city] = N'Hà Nội' OR [name] LIKE N'%Cầu Giấy%');
    IF @FacCG IS NULL SET @FacCG = 2;

    -- Cơ sở Thủ Đức
    UPDATE [core].[facilities]
    SET [code] = 'HCM-TD',
        [name] = N'Kho Thủ Đức - G1 Storage Hồ Chí Minh',
        [address_line] = N'01 Võ Văn Ngân',
        [ward] = N'Linh Chiểu',
        [district] = N'Thủ Đức',
        [city] = N'Hồ Chí Minh',
        [status] = 'active',
        [updated_at] = SYSUTCDATETIME()
    WHERE [id] = @FacTD;

    -- Cơ sở Cầu Giấy (Kích hoạt active)
    UPDATE [core].[facilities]
    SET [code] = 'HN-CG',
        [name] = N'Kho Cầu Giấy - Hà Nội Capital Storage',
        [address_line] = N'88 Cầu Giấy',
        [ward] = N'Quan Hoa',
        [district] = N'Cầu Giấy',
        [city] = N'Hà Nội',
        [status] = 'active',
        [updated_at] = SYSUTCDATETIME()
    WHERE [id] = @FacCG;

    -- Vô hiệu hóa tất cả các cơ sở khác (để hệ thống chỉ hiển thị đúng 2 cơ sở)
    UPDATE [core].[facilities]
    SET [status] = 'inactive',
        [updated_at] = SYSUTCDATETIME()
    WHERE [id] NOT IN (@FacTD, @FacCG);

    PRINT N'>>> 4. Chuẩn hóa 8 loại kho, price_ranges & biểu giá facility_rates (1.000đ - 2.000đ, 100đ/m2)...';
    -- Đảm bảo mọi unit_type đang có đều có price_range (1.000đ - 2.000đ) để thỏa trigger trg_facility_rates_validate_price_range
    MERGE INTO [core].[price_ranges] AS target
    USING (
        SELECT [id] AS unit_type_id
        FROM [core].[unit_types]
        WHERE [is_active] = 1
    ) AS src
    ON target.[unit_type_id] = src.unit_type_id
       AND target.[valid_from] <= '2026-01-01'
       AND (target.[valid_to] IS NULL OR target.[valid_to] > '2026-01-01')
    WHEN MATCHED THEN
        UPDATE SET [min_monthly_rate] = 1000.00, [max_monthly_rate] = 2000.00
    WHEN NOT MATCHED THEN
        INSERT ([unit_type_id], [min_monthly_rate], [max_monthly_rate], [valid_from], [created_at])
        VALUES (src.unit_type_id, 1000.00, 2000.00, '2026-01-01', SYSUTCDATETIME());

    -- Đảm bảo cả 2 cơ sở (@FacTD, @FacCG) đều có biểu giá facility_rates cho mọi unit_type đang active
    MERGE INTO [core].[facility_rates] AS target
    USING (
        SELECT
            f.facility_id,
            ut.[id] AS unit_type_id,
            CASE ut.[id]
                WHEN 1 THEN 1000.00
                WHEN 2 THEN 1200.00
                WHEN 3 THEN 1600.00
                WHEN 4 THEN 1800.00
                WHEN 5 THEN 2000.00
                WHEN 6 THEN 1000.00
                WHEN 7 THEN 1300.00
                WHEN 8 THEN 1400.00
                ELSE 1500.00
            END AS rate_amount
        FROM (VALUES (@FacTD), (@FacCG)) AS f(facility_id)
        CROSS JOIN [core].[unit_types] ut
        WHERE ut.[is_active] = 1
    ) AS src
    ON target.[facility_id] = src.facility_id
       AND target.[unit_type_id] = src.unit_type_id
       AND target.[valid_to] IS NULL
    WHEN MATCHED THEN
        UPDATE SET
            [monthly_rate] = src.rate_amount,
            [deposit_amount] = src.rate_amount
    WHEN NOT MATCHED THEN
        INSERT ([facility_id], [unit_type_id], [monthly_rate], [deposit_amount], [booking_fee], [valid_from], [created_at])
        VALUES (src.facility_id, src.unit_type_id, src.rate_amount, src.rate_amount, 50000.00, '2026-01-01', SYSUTCDATETIME());

    PRINT N'>>> 5. Chuẩn hóa đúng 20 ô kho mỗi cơ sở (A-101..A-110, B-101..B-110) với giá 100đ/m2...';
    -- Ẩn tất cả các ô kho ở các cơ sở không kích hoạt
    UPDATE [core].[storage_units]
    SET [is_listed] = 0,
        [updated_at] = SYSUTCDATETIME()
    WHERE [facility_id] NOT IN (@FacTD, @FacCG);

    -- Dọn dẹp các ô kho cũ ngoài danh mục A-101..A-110, B-101..B-110
    DELETE FROM [core].[unit_map_positions] 
    WHERE [unit_id] IN (
        SELECT id FROM [core].[storage_units] 
        WHERE [facility_id] IN (@FacTD, @FacCG) AND [unit_code] NOT LIKE 'A-%' AND [unit_code] NOT LIKE 'B-%'
    );
    DELETE FROM [core].[storage_units] 
    WHERE [facility_id] IN (@FacTD, @FacCG) AND [unit_code] NOT LIKE 'A-%' AND [unit_code] NOT LIKE 'B-%';

    -- Đảm bảo mỗi cơ sở đều có đủ Zone A và Zone B (chống NULL area_id)
    DECLARE @FacilityZones TABLE (
        [facility_id] BIGINT,
        [zone_label] NVARCHAR(10),
        [area_id] BIGINT
    );

    DECLARE @CurFac BIGINT;
    DECLARE fac_cur CURSOR LOCAL FAST_FORWARD FOR SELECT @FacTD UNION SELECT @FacCG;
    OPEN fac_cur;
    FETCH NEXT FROM fac_cur INTO @CurFac;

    WHILE @@FETCH_STATUS = 0
    BEGIN
        DECLARE @FloorId BIGINT = (
            SELECT TOP 1 id FROM [core].[facility_areas] 
            WHERE facility_id = @CurFac AND (code LIKE '%F1%' OR name LIKE '%Floor 1%')
            ORDER BY id ASC
        );
        IF @FloorId IS NULL
        BEGIN
            INSERT INTO [core].[facility_areas] ([facility_id], [code], [name], [area_type], [display_order], [map_metadata], [is_active])
            VALUES (@CurFac, 'F1', N'Floor 1', 'floor', 1, N'{}', 1);
            SET @FloorId = SCOPE_IDENTITY();
        END;

        DECLARE @ZaId BIGINT = (
            SELECT TOP 1 id FROM [core].[facility_areas] 
            WHERE facility_id = @CurFac AND (code LIKE '%ZA%' OR name LIKE '%Zone A%')
            ORDER BY id ASC
        );
        IF @ZaId IS NULL
        BEGIN
            INSERT INTO [core].[facility_areas] ([facility_id], [parent_area_id], [code], [name], [area_type], [display_order], [map_metadata], [is_active])
            VALUES (@CurFac, @FloorId, 'F1-ZA', N'Floor 1 - Zone A', 'zone', 1, N'{}', 1);
            SET @ZaId = SCOPE_IDENTITY();
        END;

        DECLARE @ZbId BIGINT = (
            SELECT TOP 1 id FROM [core].[facility_areas] 
            WHERE facility_id = @CurFac AND (code LIKE '%ZB%' OR name LIKE '%Zone B%')
            ORDER BY id ASC
        );
        IF @ZbId IS NULL
        BEGIN
            INSERT INTO [core].[facility_areas] ([facility_id], [parent_area_id], [code], [name], [area_type], [display_order], [map_metadata], [is_active])
            VALUES (@CurFac, @FloorId, 'F1-ZB', N'Floor 1 - Zone B', 'zone', 2, N'{}', 1);
            SET @ZbId = SCOPE_IDENTITY();
        END;

        INSERT INTO @FacilityZones ([facility_id], [zone_label], [area_id])
        VALUES (@CurFac, 'A', @ZaId), (@CurFac, 'B', @ZbId);

        FETCH NEXT FROM fac_cur INTO @CurFac;
    END;
    CLOSE fac_cur;
    DEALLOCATE fac_cur;

    -- Bảng tạm chứa thông tin 20 mẫu thiết kế ô kho chuẩn cho cả 2 cơ sở
    DECLARE @UnitTemplate TABLE (
        [unit_code] NVARCHAR(50),
        [zone_label] NVARCHAR(10),
        [unit_type_id] BIGINT,
        [type_code] NVARCHAR(50),
        [storage_category] NVARCHAR(100),
        [width_m] DECIMAL(10,2),
        [length_m] DECIMAL(10,2),
        [height_m] DECIMAL(10,2),
        [area_m2] DECIMAL(10,2),
        [base_price_sqm] DECIMAL(18,2),
        [category_surcharge] DECIMAL(18,2),
        [custom_monthly_rate] DECIMAL(18,2),
        [map_x] DECIMAL(10,2),
        [map_y] DECIMAL(10,2),
        [map_width] DECIMAL(10,2),
        [map_height] DECIMAL(10,2)
    );

    INSERT INTO @UnitTemplate
    VALUES
    -- ZONE A (A-101 -> A-110)
    (N'A-101', N'A', 1, N'S-DRY', N'Kho hàng khô', 1.50, 2.00, 2.50, 3.00, 100.00, 100.00, 1000.00, 5.00, 5.00, 22.00, 16.00),
    (N'A-102', N'A', 1, N'S-DRY', N'Kho hàng khô', 1.50, 2.00, 2.50, 3.00, 100.00, 100.00, 1000.00, 32.00, 5.00, 22.00, 16.00),
    (N'A-103', N'A', 6, N'MINI-DRY', N'Kho hàng khô', 1.00, 1.00, 1.20, 1.00, 100.00, 100.00, 1000.00, 59.00, 5.00, 22.00, 16.00),
    (N'A-104', N'A', 6, N'MINI-DRY', N'Kho hàng khô', 1.00, 1.00, 1.20, 1.00, 100.00, 100.00, 1000.00, 86.00, 5.00, 22.00, 16.00),
    (N'A-105', N'A', 2, N'M-DRY', N'Kho hàng khô', 2.00, 3.00, 2.50, 6.00, 100.00, 100.00, 1200.00, 113.00, 5.00, 22.00, 16.00),
    (N'A-106', N'A', 2, N'M-DRY', N'Kho hàng khô', 2.00, 3.00, 2.50, 6.00, 100.00, 100.00, 1200.00, 5.00, 35.00, 22.00, 16.00),
    (N'A-107', N'A', 7, N'S-SEAFOOD', N'Kho lạnh / Thủy hải sản', 1.50, 2.00, 2.50, 3.00, 100.00, 1000.00, 1300.00, 32.00, 35.00, 22.00, 16.00),
    (N'A-108', N'A', 7, N'S-SEAFOOD', N'Kho lạnh / Thủy hải sản', 1.50, 2.00, 2.50, 3.00, 100.00, 1000.00, 1300.00, 59.00, 35.00, 22.00, 16.00),
    (N'A-109', N'A', 8, N'M-WARM', N'Kho sưởi ấm', 2.00, 3.00, 2.50, 6.00, 100.00, 800.00, 1400.00, 86.00, 35.00, 22.00, 16.00),
    (N'A-110', N'A', 8, N'M-WARM', N'Kho sưởi ấm', 2.00, 3.00, 2.50, 6.00, 100.00, 800.00, 1400.00, 113.00, 35.00, 22.00, 16.00),

    -- ZONE B (B-101 -> B-110)
    (N'B-101', N'B', 1, N'S-DRY', N'Kho hàng khô', 1.50, 2.00, 2.50, 3.00, 100.00, 100.00, 1000.00, 5.00, 5.00, 22.00, 16.00),
    (N'B-102', N'B', 1, N'S-DRY', N'Kho hàng khô', 1.50, 2.00, 2.50, 3.00, 100.00, 100.00, 1000.00, 32.00, 5.00, 22.00, 16.00),
    (N'B-103', N'B', 2, N'M-DRY', N'Kho hàng khô', 2.00, 3.00, 2.50, 6.00, 100.00, 100.00, 1200.00, 59.00, 5.00, 22.00, 16.00),
    (N'B-104', N'B', 2, N'M-DRY', N'Kho hàng khô', 2.00, 3.00, 2.50, 6.00, 100.00, 100.00, 1200.00, 86.00, 5.00, 22.00, 16.00),
    (N'B-105', N'B', 7, N'S-SEAFOOD', N'Kho lạnh / Thủy hải sản', 1.50, 2.00, 2.50, 3.00, 100.00, 1000.00, 1300.00, 113.00, 5.00, 22.00, 16.00),
    (N'B-106', N'B', 7, N'S-SEAFOOD', N'Kho lạnh / Thủy hải sản', 1.50, 2.00, 2.50, 3.00, 100.00, 1000.00, 1300.00, 5.00, 35.00, 22.00, 16.00),
    (N'B-107', N'B', 8, N'M-WARM', N'Kho sưởi ấm', 2.00, 3.00, 2.50, 6.00, 100.00, 800.00, 1400.00, 32.00, 35.00, 22.00, 16.00),
    (N'B-108', N'B', 8, N'M-WARM', N'Kho sưởi ấm', 2.00, 3.00, 2.50, 6.00, 100.00, 800.00, 1400.00, 59.00, 35.00, 22.00, 16.00),
    (N'B-109', N'B', 5, N'XL-CLIMATE', N'Kho mát điều hòa', 4.00, 4.00, 3.00, 16.00, 100.00, 500.00, 2000.00, 86.00, 35.00, 22.00, 16.00),
    (N'B-110', N'B', 5, N'XL-CLIMATE', N'Kho mát điều hòa', 4.00, 4.00, 3.00, 16.00, 100.00, 500.00, 2000.00, 113.00, 35.00, 22.00, 16.00);

    MERGE INTO [core].[storage_units] AS target
    USING (
        SELECT 
            f.fac_id AS facility_id,
            u.unit_code,
            z.area_id,
            u.zone_label,
            N'1' AS floor_label,
            u.unit_type_id,
            u.storage_category,
            u.width_m AS custom_width_m,
            u.length_m AS custom_length_m,
            u.height_m AS custom_height_m,
            u.area_m2 AS custom_area_m2,
            u.base_price_sqm AS base_price_per_sqm,
            u.category_surcharge,
            u.custom_monthly_rate,
            u.storage_category + N' (' + CAST(u.area_m2 AS NVARCHAR(10)) + N' m2)' AS notes,
            CASE WHEN f.fac_id = @FacTD AND u.unit_code = 'A-101' THEN 'occupied' ELSE 'available' END AS physical_status,
            1 AS is_listed
        FROM (SELECT @FacTD AS fac_id UNION SELECT @FacCG) f
        CROSS JOIN @UnitTemplate u
        JOIN @FacilityZones z ON z.facility_id = f.fac_id AND z.zone_label = u.zone_label
    ) AS src
    ON (target.facility_id = src.facility_id AND target.unit_code = src.unit_code)
    WHEN MATCHED THEN
        UPDATE SET 
            target.unit_type_id = src.unit_type_id,
            target.area_id = src.area_id,
            target.floor_label = src.floor_label,
            target.zone_label = src.zone_label,
            target.physical_status = src.physical_status,
            target.is_listed = src.is_listed,
            target.custom_width_m = src.custom_width_m,
            target.custom_length_m = src.custom_length_m,
            target.custom_height_m = src.custom_height_m,
            target.custom_area_m2 = src.custom_area_m2,
            target.storage_category = src.storage_category,
            target.base_price_per_sqm = src.base_price_per_sqm,
            target.category_surcharge = src.category_surcharge,
            target.custom_monthly_rate = src.custom_monthly_rate,
            target.notes = src.notes,
            target.updated_at = SYSUTCDATETIME()
    WHEN NOT MATCHED THEN
        INSERT (
            facility_id, unit_type_id, area_id, unit_code,
            floor_label, zone_label, physical_status, is_listed,
            custom_width_m, custom_length_m, custom_height_m, custom_area_m2,
            storage_category, base_price_per_sqm, category_surcharge,
            custom_monthly_rate, notes, created_at, updated_at
        )
        VALUES (
            src.facility_id, src.unit_type_id, src.area_id, src.unit_code,
            src.floor_label, src.zone_label, src.physical_status, src.is_listed,
            src.custom_width_m, src.custom_length_m, src.custom_height_m, src.custom_area_m2,
            src.storage_category, src.base_price_per_sqm, src.category_surcharge,
            src.custom_monthly_rate, src.notes, SYSUTCDATETIME(), SYSUTCDATETIME()
        );

    -- Đồng bộ sơ đồ vị trí [core].[unit_map_positions]
    MERGE INTO [core].[unit_map_positions] AS target
    USING (
        SELECT 
            u.id AS unit_id,
            u.area_id,
            t.map_x AS x,
            t.map_y AS y,
            t.map_width AS width,
            t.map_height AS height,
            0 AS rotation_degrees,
            N'{}' AS metadata
        FROM [core].[storage_units] u
        JOIN @UnitTemplate t ON u.unit_code = t.unit_code
        WHERE u.facility_id IN (@FacTD, @FacCG)
    ) AS src
    ON (target.unit_id = src.unit_id)
    WHEN MATCHED THEN
        UPDATE SET 
            target.area_id = src.area_id,
            target.x = src.x,
            target.y = src.y,
            target.width = src.width,
            target.height = src.height,
            target.rotation_degrees = src.rotation_degrees
    WHEN NOT MATCHED THEN
        INSERT (unit_id, area_id, x, y, width, height, rotation_degrees, metadata)
        VALUES (src.unit_id, src.area_id, src.x, src.y, src.width, src.height, src.rotation_degrees, src.metadata);

    PRINT N'>>> 6. Tạo/Cập nhật các tài khoản với MẬT KHẨU = 1...';
    -- Mật khẩu "1" (BCrypt factor 11): $2a$11$HWcRgUvFaROkssbvAG.1COvFAbaL1dHcF0tCNYHP5B3vyCsdSGZ0O
    DECLARE @PasswordHash NVARCHAR(255) = N'$2a$11$HWcRgUvFaROkssbvAG.1COvFAbaL1dHcF0tCNYHP5B3vyCsdSGZ0O';
    DECLARE @RoleCustomerId SMALLINT = (SELECT TOP 1 [id] FROM [core].[roles] WHERE [code] = 'storage_customer');
    DECLARE @RoleStaffId    SMALLINT = (SELECT TOP 1 [id] FROM [core].[roles] WHERE [code] = 'facility_staff');
    DECLARE @RoleManagerId  SMALLINT = (SELECT TOP 1 [id] FROM [core].[roles] WHERE [code] = 'facility_manager');
    DECLARE @RoleAdminId    SMALLINT = (SELECT TOP 1 [id] FROM [core].[roles] WHERE [code] = 'system_administrator');
    DECLARE @RoleOpsId      SMALLINT = (SELECT TOP 1 [id] FROM [core].[roles] WHERE [code] = 'business_operations_manager');
    IF @RoleOpsId IS NULL
    BEGIN
        INSERT INTO [core].[roles] ([code], [display_name], [description])
        VALUES ('business_operations_manager', 'Business Operations Manager', 'System-wide facilities, rental policies, price ranges, fees, promotions and reports');
        SET @RoleOpsId = SCOPE_IDENTITY();
    END

    -- 6.0. BUSINESS OPERATIONS MANAGER (operations@gmail.com)
    IF NOT EXISTS (SELECT 1 FROM [core].[users] WHERE [email] = 'operations@gmail.com')
    BEGIN
        INSERT INTO [core].[users] ([email], [phone_number], [password_hash], [status], [created_at], [updated_at])
        VALUES ('operations@gmail.com', '0909000006', @PasswordHash, 'active', SYSUTCDATETIME(), SYSUTCDATETIME());
    END
    ELSE
    BEGIN
        UPDATE [core].[users]
        SET [phone_number] = '0909000006', [password_hash] = @PasswordHash, [status] = 'active', [updated_at] = SYSUTCDATETIME()
        WHERE [email] = 'operations@gmail.com';
    END

    DECLARE @OpsId BIGINT = (SELECT [id] FROM [core].[users] WHERE [email] = 'operations@gmail.com');
    DELETE FROM [core].[user_roles] WHERE [user_id] = @OpsId;
    INSERT INTO [core].[user_roles] ([user_id], [role_id]) VALUES (@OpsId, @RoleOpsId);
    IF NOT EXISTS (SELECT 1 FROM [core].[employee_profiles] WHERE [user_id] = @OpsId)
        INSERT INTO [core].[employee_profiles] ([user_id], [employee_code], [full_name], [hire_date], [employment_status], [created_at], [updated_at])
        VALUES (@OpsId, 'OPS-001', N'Nguyễn Văn Vận Hành', '2026-01-01', 'active', SYSUTCDATETIME(), SYSUTCDATETIME());
    ELSE
        UPDATE [core].[employee_profiles] SET [full_name] = N'Nguyễn Văn Vận Hành', [employment_status] = 'active' WHERE [user_id] = @OpsId;

    -- 6.1. ADMIN (admin@gmail.com)
    IF NOT EXISTS (SELECT 1 FROM [core].[users] WHERE [email] = 'admin@gmail.com')
    BEGIN
        INSERT INTO [core].[users] ([email], [phone_number], [password_hash], [status], [created_at], [updated_at])
        VALUES ('admin@gmail.com', '0909000001', @PasswordHash, 'active', SYSUTCDATETIME(), SYSUTCDATETIME());
    END
    ELSE
    BEGIN
        UPDATE [core].[users]
        SET [password_hash] = @PasswordHash, [status] = 'active', [updated_at] = SYSUTCDATETIME()
        WHERE [email] = 'admin@gmail.com';
    END

    DECLARE @AdminId BIGINT = (SELECT [id] FROM [core].[users] WHERE [email] = 'admin@gmail.com');
    DELETE FROM [core].[user_roles] WHERE [user_id] = @AdminId;
    INSERT INTO [core].[user_roles] ([user_id], [role_id]) VALUES (@AdminId, @RoleAdminId);

    IF NOT EXISTS (SELECT 1 FROM [core].[employee_profiles] WHERE [user_id] = @AdminId)
        INSERT INTO [core].[employee_profiles] ([user_id], [employee_code], [full_name], [hire_date], [employment_status], [created_at], [updated_at])
        VALUES (@AdminId, 'ADM-001', N'Lê Hoàng Long', '2026-01-01', 'active', SYSUTCDATETIME(), SYSUTCDATETIME());
    ELSE
        UPDATE [core].[employee_profiles] SET [full_name] = N'Lê Hoàng Long', [employment_status] = 'active' WHERE [user_id] = @AdminId;

    -- 6.2. MANAGER THỦ ĐỨC (manager@gmail.com) -> Cơ sở 1
    IF NOT EXISTS (SELECT 1 FROM [core].[users] WHERE [email] = 'manager@gmail.com')
    BEGIN
        INSERT INTO [core].[users] ([email], [phone_number], [password_hash], [status], [created_at], [updated_at])
        VALUES ('manager@gmail.com', '0909000002', @PasswordHash, 'active', SYSUTCDATETIME(), SYSUTCDATETIME());
    END
    ELSE
    BEGIN
        UPDATE [core].[users]
        SET [password_hash] = @PasswordHash, [status] = 'active', [updated_at] = SYSUTCDATETIME()
        WHERE [email] = 'manager@gmail.com';
    END

    DECLARE @ManagerId BIGINT = (SELECT [id] FROM [core].[users] WHERE [email] = 'manager@gmail.com');
    DELETE FROM [core].[user_roles] WHERE [user_id] = @ManagerId;
    INSERT INTO [core].[user_roles] ([user_id], [role_id]) VALUES (@ManagerId, @RoleManagerId);

    IF NOT EXISTS (SELECT 1 FROM [core].[employee_profiles] WHERE [user_id] = @ManagerId)
        INSERT INTO [core].[employee_profiles] ([user_id], [employee_code], [full_name], [hire_date], [employment_status], [created_at], [updated_at])
        VALUES (@ManagerId, 'MGR-HCM-TD', N'Nguyễn Văn An (Quản lý Thủ Đức)', '2026-01-01', 'active', SYSUTCDATETIME(), SYSUTCDATETIME());
    ELSE
        UPDATE [core].[employee_profiles] SET [full_name] = N'Nguyễn Văn An (Quản lý Thủ Đức)', [employment_status] = 'active' WHERE [user_id] = @ManagerId;

    DELETE FROM [core].[staff_facility_assignments] WHERE [employee_id] = @ManagerId;
    INSERT INTO [core].[staff_facility_assignments] ([employee_id], [facility_id], [assignment_role], [starts_at], [assigned_by], [created_at])
    VALUES (@ManagerId, @FacTD, 'facility_manager', '2026-01-01', @AdminId, SYSUTCDATETIME());

    -- 6.3. MANAGER CẦU GIẤY (manager1@gmail.com) -> Cơ sở Cầu Giấy (@FacCG)
    IF NOT EXISTS (SELECT 1 FROM [core].[users] WHERE [email] = 'manager1@gmail.com')
    BEGIN
        INSERT INTO [core].[users] ([email], [phone_number], [password_hash], [status], [created_at], [updated_at])
        VALUES ('manager1@gmail.com', '0909000004', @PasswordHash, 'active', SYSUTCDATETIME(), SYSUTCDATETIME());
    END
    ELSE
    BEGIN
        UPDATE [core].[users]
        SET [password_hash] = @PasswordHash, [status] = 'active', [updated_at] = SYSUTCDATETIME()
        WHERE [email] = 'manager1@gmail.com';
    END

    DECLARE @Manager1Id BIGINT = (SELECT [id] FROM [core].[users] WHERE [email] = 'manager1@gmail.com');
    DELETE FROM [core].[user_roles] WHERE [user_id] = @Manager1Id;
    INSERT INTO [core].[user_roles] ([user_id], [role_id]) VALUES (@Manager1Id, @RoleManagerId);

    IF NOT EXISTS (SELECT 1 FROM [core].[employee_profiles] WHERE [user_id] = @Manager1Id)
        INSERT INTO [core].[employee_profiles] ([user_id], [employee_code], [full_name], [hire_date], [employment_status], [created_at], [updated_at])
        VALUES (@Manager1Id, 'MGR-HN-CG', N'Trần Văn Bình (Quản lý Cầu Giấy)', '2026-01-01', 'active', SYSUTCDATETIME(), SYSUTCDATETIME());
    ELSE
        UPDATE [core].[employee_profiles] SET [full_name] = N'Trần Văn Bình (Quản lý Cầu Giấy)', [employment_status] = 'active' WHERE [user_id] = @Manager1Id;

    DELETE FROM [core].[staff_facility_assignments] WHERE [employee_id] = @Manager1Id;
    INSERT INTO [core].[staff_facility_assignments] ([employee_id], [facility_id], [assignment_role], [starts_at], [assigned_by], [created_at])
    VALUES (@Manager1Id, @FacCG, 'facility_manager', '2026-01-01', @AdminId, SYSUTCDATETIME());

    -- 6.4. STAFF THỦ ĐỨC (staff@gmail.com) -> Cơ sở Thủ Đức (@FacTD)
    IF NOT EXISTS (SELECT 1 FROM [core].[users] WHERE [email] = 'staff@gmail.com')
    BEGIN
        INSERT INTO [core].[users] ([email], [phone_number], [password_hash], [status], [created_at], [updated_at])
        VALUES ('staff@gmail.com', '0909000003', @PasswordHash, 'active', SYSUTCDATETIME(), SYSUTCDATETIME());
    END
    ELSE
    BEGIN
        UPDATE [core].[users]
        SET [password_hash] = @PasswordHash, [status] = 'active', [updated_at] = SYSUTCDATETIME()
        WHERE [email] = 'staff@gmail.com';
    END

    DECLARE @StaffId BIGINT = (SELECT [id] FROM [core].[users] WHERE [email] = 'staff@gmail.com');
    DELETE FROM [core].[user_roles] WHERE [user_id] = @StaffId;
    INSERT INTO [core].[user_roles] ([user_id], [role_id]) VALUES (@StaffId, @RoleStaffId);

    IF NOT EXISTS (SELECT 1 FROM [core].[employee_profiles] WHERE [user_id] = @StaffId)
        INSERT INTO [core].[employee_profiles] ([user_id], [employee_code], [full_name], [hire_date], [employment_status], [created_at], [updated_at])
        VALUES (@StaffId, 'STF-HCM-TD', N'Lê Thị Mai (Nhân viên Thủ Đức)', '2026-01-01', 'active', SYSUTCDATETIME(), SYSUTCDATETIME());
    ELSE
        UPDATE [core].[employee_profiles] SET [full_name] = N'Lê Thị Mai (Nhân viên Thủ Đức)', [employment_status] = 'active' WHERE [user_id] = @StaffId;

    DELETE FROM [core].[staff_facility_assignments] WHERE [employee_id] = @StaffId;
    INSERT INTO [core].[staff_facility_assignments] ([employee_id], [facility_id], [assignment_role], [starts_at], [assigned_by], [created_at])
    VALUES (@StaffId, @FacTD, 'facility_staff', '2026-01-01', @AdminId, SYSUTCDATETIME());

    -- 6.5. STAFF CẦU GIẤY (staff1@gmail.com) -> Cơ sở Cầu Giấy (@FacCG)
    IF NOT EXISTS (SELECT 1 FROM [core].[users] WHERE [email] = 'staff1@gmail.com')
    BEGIN
        INSERT INTO [core].[users] ([email], [phone_number], [password_hash], [status], [created_at], [updated_at])
        VALUES ('staff1@gmail.com', '0909000005', @PasswordHash, 'active', SYSUTCDATETIME(), SYSUTCDATETIME());
    END
    ELSE
    BEGIN
        UPDATE [core].[users]
        SET [password_hash] = @PasswordHash, [status] = 'active', [updated_at] = SYSUTCDATETIME()
        WHERE [email] = 'staff1@gmail.com';
    END

    DECLARE @Staff1Id BIGINT = (SELECT [id] FROM [core].[users] WHERE [email] = 'staff1@gmail.com');
    DELETE FROM [core].[user_roles] WHERE [user_id] = @Staff1Id;
    INSERT INTO [core].[user_roles] ([user_id], [role_id]) VALUES (@Staff1Id, @RoleStaffId);

    IF NOT EXISTS (SELECT 1 FROM [core].[employee_profiles] WHERE [user_id] = @Staff1Id)
        INSERT INTO [core].[employee_profiles] ([user_id], [employee_code], [full_name], [hire_date], [employment_status], [created_at], [updated_at])
        VALUES (@Staff1Id, 'STF-HN-CG', N'Phạm Minh Tuấn (Nhân viên Cầu Giấy)', '2026-01-01', 'active', SYSUTCDATETIME(), SYSUTCDATETIME());
    ELSE
        UPDATE [core].[employee_profiles] SET [full_name] = N'Phạm Minh Tuấn (Nhân viên Cầu Giấy)', [employment_status] = 'active' WHERE [user_id] = @Staff1Id;

    DELETE FROM [core].[staff_facility_assignments] WHERE [employee_id] = @Staff1Id;
    INSERT INTO [core].[staff_facility_assignments] ([employee_id], [facility_id], [assignment_role], [starts_at], [assigned_by], [created_at])
    VALUES (@Staff1Id, @FacCG, 'facility_staff', '2026-01-01', @AdminId, SYSUTCDATETIME());

    -- 6.6. CUSTOMER (customer@gmail.com)
    IF NOT EXISTS (SELECT 1 FROM [core].[users] WHERE [email] = 'customer@gmail.com')
    BEGIN
        INSERT INTO [core].[users] ([email], [phone_number], [password_hash], [status], [created_at], [updated_at])
        VALUES ('customer@gmail.com', '0901234567', @PasswordHash, 'active', SYSUTCDATETIME(), SYSUTCDATETIME());
    END
    ELSE
    BEGIN
        UPDATE [core].[users]
        SET [password_hash] = @PasswordHash, [status] = 'active', [updated_at] = SYSUTCDATETIME()
        WHERE [email] = 'customer@gmail.com';
    END

    DECLARE @CustomerId BIGINT = (SELECT [id] FROM [core].[users] WHERE [email] = 'customer@gmail.com');
    DELETE FROM [core].[user_roles] WHERE [user_id] = @CustomerId;
    INSERT INTO [core].[user_roles] ([user_id], [role_id]) VALUES (@CustomerId, @RoleCustomerId);

    IF NOT EXISTS (SELECT 1 FROM [core].[customer_profiles] WHERE [user_id] = @CustomerId)
        INSERT INTO [core].[customer_profiles] ([user_id], [full_name], [identity_number], [address], [created_at], [updated_at])
        VALUES (@CustomerId, N'Võ Thái Hoàng Khôi', '079123456789', N'Thành phố Thủ Đức, TP. Hồ Chí Minh', SYSUTCDATETIME(), SYSUTCDATETIME());
    ELSE
        UPDATE [core].[customer_profiles] SET [full_name] = N'Võ Thái Hoàng Khôi', [identity_number] = '079123456789', [address] = N'Thành phố Thủ Đức, TP. Hồ Chí Minh' WHERE [user_id] = @CustomerId;

    -- Đồng bộ luôn tài khoản yu9696000@gmail.com (nếu có)
    IF EXISTS (SELECT 1 FROM [core].[users] WHERE [email] = 'yu9696000@gmail.com')
    BEGIN
        UPDATE [core].[users] SET [password_hash] = @PasswordHash, [status] = 'active' WHERE [email] = 'yu9696000@gmail.com';
        DECLARE @YuId BIGINT = (SELECT [id] FROM [core].[users] WHERE [email] = 'yu9696000@gmail.com');
        DELETE FROM [core].[user_roles] WHERE [user_id] = @YuId;
        INSERT INTO [core].[user_roles] ([user_id], [role_id]) VALUES (@YuId, 1);
    END

    PRINT N'>>> 7. Tạo hợp đồng thuê TRỄ HẠN ĐÚNG 1 NGÀY cho customer@gmail.com...';
    -- Tính toán ngày: Ngày hết hạn hợp đồng = hôm qua (trễ hạn đúng 1 ngày so với ngày hiện tại)
    DECLARE @Today DATE = CAST(GETDATE() AS DATE);
    DECLARE @Yesterday DATE = DATEADD(DAY, -1, @Today);
    DECLARE @StartDate DATE = DATEADD(MONTH, -1, @Yesterday);

    DECLARE @UnitA101_TD BIGINT = (SELECT TOP 1 id FROM [core].[storage_units] WHERE facility_id = @FacTD AND unit_code = 'A-101');

    -- 7.1. Đơn đặt chỗ (converted)
    DECLARE @FacRate1 BIGINT = (SELECT TOP 1 id FROM [core].[facility_rates] WHERE facility_id = @FacTD AND unit_type_id = 1);
    IF @FacRate1 IS NULL SET @FacRate1 = 1;

    INSERT INTO [core].[reservations] (
        [reservation_code], [customer_id], [facility_id], [unit_type_id], [facility_rate_id],
        [start_date], [end_date], [monthly_rate_snapshot], [deposit_snapshot], [booking_fee_snapshot],
        [discount_snapshot], [quoted_total], [hold_until], [status], [confirmed_at], [created_at], [updated_at]
    )
    VALUES (
        'RES-HCM-OVERDUE-01', @CustomerId, @FacTD, 1, @FacRate1,
        @StartDate, @Yesterday, 1000.00, 1000.00, 0.00,
        0.00, 2000.00, DATEADD(MINUTE, 15, CAST(@StartDate AS DATETIME2)), 'converted',
        CAST(@StartDate AS DATETIME2), CAST(@StartDate AS DATETIME2), CAST(@StartDate AS DATETIME2)
    );

    DECLARE @ResId BIGINT = SCOPE_IDENTITY();

    -- 7.2. Hợp đồng thuê A-101 (Thủ Đức): Bắt đầu @StartDate, hết hạn @Yesterday -> TRỄ HẠN ĐÚNG 1 NGÀY
    INSERT INTO [core].[rental_agreements] (
        [agreement_no], [reservation_id], [customer_id], [facility_id], [policy_version_id],
        [start_date], [end_date], [monthly_rate_snapshot], [deposit_snapshot], [deposit_balance],
        [status], [signed_at], [checked_in_at], [created_at], [updated_at]
    )
    VALUES (
        'AGR-HCM-OVERDUE-01', @ResId, @CustomerId, @FacTD, 1,
        @StartDate, @Yesterday, 1000.00, 1000.00, 1000.00,
        'overdue', CAST(@StartDate AS DATETIME2), CAST(@StartDate AS DATETIME2),
        CAST(@StartDate AS DATETIME2), SYSUTCDATETIME()
    );

    DECLARE @AgrId BIGINT = SCOPE_IDENTITY();

    -- 7.3. Phân bổ ô kho A-101 cho hợp đồng này
    INSERT INTO [core].[unit_allocations] (
        [storage_unit_id], [agreement_id], [allocation_kind],
        [allocation_start_date], [allocation_end_date], [status],
        [assigned_by], [created_at]
    )
    VALUES (
        @UnitA101_TD, @AgrId, 'rental',
        @StartDate, @Yesterday, 'active',
        @StaffId, CAST(@StartDate AS DATETIME2)
    );

    -- 7.4. Mã PIN mở kho: Trạng thái suspended (bị khóa cửa do trễ hạn thanh toán)
    INSERT INTO [core].[access_credentials] (
        [agreement_id], [credential_type], [secret_digest], [display_hint],
        [status], [issued_at], [issued_by], [created_at]
    )
    VALUES (
        @AgrId, 'pin', '123456', '123456',
        'suspended', CAST(@StartDate AS DATETIME2), @StaffId, CAST(@StartDate AS DATETIME2)
    );

    -- 7.5. Hóa đơn 1 (Tháng đầu + Cọc): Đã thanh toán đầy đủ lúc ký hợp đồng
    INSERT INTO [core].[invoices] (
        [invoice_no], [customer_id], [agreement_id], [billing_period],
        [issue_date], [due_date], [currency], [subtotal_amount], [discount_amount], [tax_amount],
        [total_amount], [paid_amount], [status], [opened_at], [created_at], [updated_at]
    )
    VALUES (
        'INV-INIT-OVERDUE-01', @CustomerId, @AgrId, 'INITIAL_PERIOD',
        @StartDate, @StartDate, 'VND', 2000.00, 0.00, 0.00,
        2000.00, 2000.00, 'paid', CAST(@StartDate AS DATETIME2), CAST(@StartDate AS DATETIME2), CAST(@StartDate AS DATETIME2)
    );

    DECLARE @Inv1Id BIGINT = SCOPE_IDENTITY();

    INSERT INTO [core].[invoice_lines] ([invoice_id], [line_type], [description], [quantity], [unit_price])
    VALUES
        (@Inv1Id, 'rent', N'Tiền thuê tháng đầu ô kho A-101', 1, 1000.00),
        (@Inv1Id, 'deposit', N'Tiền cọc bảo đảm ô kho A-101', 1, 1000.00);

    INSERT INTO [core].[payments] (
        [customer_id], [target_invoice_id], [amount], [currency],
        [method], [provider], [provider_transaction_id], [idempotency_key],
        [status], [paid_at], [created_at], [updated_at]
    )
    VALUES (
        @CustomerId, @Inv1Id, 2000.00, 'VND',
        'vnpay', 'VNPAY', 'PAY-INIT-001', 'IDEMP-INIT-001',
        'succeeded', CAST(@StartDate AS DATETIME2), CAST(@StartDate AS DATETIME2), CAST(@StartDate AS DATETIME2)
    );

    DECLARE @PayId BIGINT = SCOPE_IDENTITY();
    INSERT INTO [core].[payment_allocations] ([payment_id], [invoice_id], [allocated_amount], [allocated_at])
    VALUES (@PayId, @Inv1Id, 2000.00, CAST(@StartDate AS DATETIME2));

    -- 7.6. Hóa đơn 2 (Hóa đơn gia hạn tự động): Đến hạn hôm qua (@Yesterday), CHƯA THANH TOÁN -> TRỄ HẠN 1 NGÀY
    INSERT INTO [core].[invoices] (
        [invoice_no], [customer_id], [agreement_id], [billing_period],
        [issue_date], [due_date], [currency], [subtotal_amount], [discount_amount], [tax_amount],
        [total_amount], [paid_amount], [status], [opened_at], [created_at], [updated_at]
    )
    VALUES (
        'INV-RENEW-OVERDUE-01', @CustomerId, @AgrId, 'RENEWAL_MONTH_2',
        DATEADD(DAY, -7, @Yesterday), @Yesterday, 'VND', 1000.00, 0.00, 0.00,
        1000.00, 0.00, 'overdue', CAST(DATEADD(DAY, -7, @Yesterday) AS DATETIME2), CAST(DATEADD(DAY, -7, @Yesterday) AS DATETIME2), SYSUTCDATETIME()
    );

    DECLARE @Inv2Id BIGINT = SCOPE_IDENTITY();

    INSERT INTO [core].[invoice_lines] ([invoice_id], [line_type], [description], [quantity], [unit_price])
    VALUES
        (@Inv2Id, 'renewal', N'Cước thuê gia hạn ô kho A-101 (Kỳ 2)', 1, 1000.00);

    -- 7.7. Tạo vụ nợ quá hạn Delinquency Case
    INSERT INTO [core].[delinquency_cases] (
        [agreement_id], [invoice_id], [status], [opened_at], [grace_ends_at], [outstanding_snapshot], [notes]
    )
    VALUES (
        @AgrId, @Inv2Id, 'delinquent', CAST(@Yesterday AS DATETIME2), CAST(@Today AS DATETIME2), 1000.00,
        N'Hợp đồng quá hạn 1 ngày. Chưa thanh toán hóa đơn gia hạn INV-RENEW-OVERDUE-01.'
    );

    -- 7.8. Thông báo gửi đến khách hàng
    INSERT INTO [core].[notifications] (
        [user_id], [channel], [template_code], [subject], [payload], [status], [scheduled_at], [sent_at], [attempts], [created_at]
    )
    VALUES (
        @CustomerId, 'in_app', 'AGREEMENT_OVERDUE',
        N'Cảnh báo: Hợp đồng thuê ô kho A-101 đã quá hạn thanh toán 1 ngày',
        N'{"agreementId":' + CAST(@AgrId AS NVARCHAR(20)) + N', "unitCode":"A-101", "daysPastDue":1, "amountDue":1000}',
        'sent', CAST(@Yesterday AS DATETIME2), CAST(@Yesterday AS DATETIME2), 1, CAST(@Yesterday AS DATETIME2)
    );

    -- 7.9. Đảm bảo pricing_configs, storage_categories, policy rental_terms, fee_rules, access_points & ca trực hôm nay
    IF OBJECT_ID(N'[core].[pricing_configs]', N'U') IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM [core].[pricing_configs])
    BEGIN
        INSERT INTO [core].[pricing_configs] ([price_per_square_meter]) VALUES (100.00);
    END;

    IF OBJECT_ID(N'[core].[storage_categories]', N'U') IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM [core].[storage_categories])
    BEGIN
        INSERT INTO [core].[storage_categories] ([name], [surcharge_amount], [is_active])
        VALUES
            (N'Kho hàng khô', 0.00, 1),
            (N'Kho mát điều hòa', 500000.00, 1),
            (N'Kho lạnh / Thủy hải sản', 1000000.00, 1),
            (N'Kho sưởi ấm', 800000.00, 1);
    END;

    UPDATE [core].[policy_versions]
    SET [content] = N'{"minimum_months":1,"billing_cycle":"monthly","basic_cleaning_included":false}'
    WHERE [policy_type] = N'rental_terms'
      AND [version] = N'2026.1'
      AND [content] NOT LIKE N'%basic_cleaning_included%';

    IF NOT EXISTS (SELECT 1 FROM [core].[fee_rules] WHERE [code] = N'CROSS_FACILITY_PROCESSING_FEE' AND [facility_id] IS NULL)
    BEGIN
        INSERT INTO [core].[fee_rules] (
            [facility_id], [code], [fee_type], [calculation_method], [amount],
            [grace_days], [conditions], [valid_from], [valid_to], [is_active], [created_by]
        )
        VALUES
            (NULL, N'CROSS_FACILITY_PROCESSING_FEE', N'transfer_processing_fee', N'flat', 150000.00, 0,
             N'{"scope":"cross_facility","reason":"Initial default cross-facility transfer processing fee policy"}',
             CONVERT(date, '2026-01-01', 23), NULL, 1, @OpsId);
    END;

    IF NOT EXISTS (SELECT 1 FROM [core].[access_points] WHERE [facility_id] = @FacTD)
    BEGIN
        INSERT INTO [core].[access_points] ([facility_id], [code], [name], [access_point_type], [external_device_code], [status])
        VALUES
            (@FacTD, 'GATE-01', N'Cổng chính Thủ Đức', 'gate', 'DEMO-GATE-HCM-01', 'active'),
            (@FacTD, 'DOOR-A', N'Cửa khu A Thủ Đức', 'building_door', 'DEMO-DOOR-HCM-A', 'active');
    END;

    IF NOT EXISTS (SELECT 1 FROM [core].[access_points] WHERE [facility_id] = @FacCG)
    BEGIN
        INSERT INTO [core].[access_points] ([facility_id], [code], [name], [access_point_type], [external_device_code], [status])
        VALUES
            (@FacCG, 'HN-GATE-01', N'Cổng chính Cầu Giấy', 'gate', 'DEMO-GATE-HN-01', 'active'),
            (@FacCG, 'HN-DOOR-A', N'Cửa khu A Cầu Giấy', 'building_door', 'DEMO-DOOR-HN-A', 'active');
    END;

    -- Làm mới ca trực hôm nay (Group 5/6/7) cho cả 2 cơ sở
    DELETE FROM [core].[shift_assignments];
    DELETE FROM [core].[staff_shifts];

    DECLARE @ShiftStart DATETIMEOFFSET(7) = CAST(CAST(SYSUTCDATETIME() AS DATE) AS DATETIMEOFFSET(7));
    DECLARE @ShiftEnd   DATETIMEOFFSET(7) = DATEADD(DAY, 1, @ShiftStart);

    INSERT INTO [core].[staff_shifts] ([facility_id], [shift_name], [starts_at], [ends_at], [status], [created_by])
    VALUES (@FacTD, N'Ca trực cả ngày Thủ Đức (Demo)', @ShiftStart, @ShiftEnd, 'open', @ManagerId);
    DECLARE @ShiftTD BIGINT = SCOPE_IDENTITY();

    INSERT INTO [core].[staff_shifts] ([facility_id], [shift_name], [starts_at], [ends_at], [status], [created_by])
    VALUES (@FacCG, N'Ca trực cả ngày Cầu Giấy (Demo)', @ShiftStart, @ShiftEnd, 'open', @Manager1Id);
    DECLARE @ShiftCG BIGINT = SCOPE_IDENTITY();

    INSERT INTO [core].[shift_assignments] ([shift_id], [employee_id], [duty_role], [check_in_at], [status])
    VALUES
        (@ShiftTD, @StaffId, 'staff', SYSUTCDATETIME(), 'checked_in'),
        (@ShiftCG, @Staff1Id, 'staff', SYSUTCDATETIME(), 'checked_in');

    PRINT N'>>> 8. Bật lại & xác thực toàn bộ constraints và triggers...';
    EXEC sp_msforeachtable 'ALTER TABLE ? WITH CHECK CHECK CONSTRAINT ALL';
    EXEC sp_msforeachtable 'ALTER TABLE ? ENABLE TRIGGER ALL';

    COMMIT TRANSACTION;
    PRINT N'======================================================================';
    PRINT N'>>> THIẾT LẬP DATABASE VÀ TẠO DỮ LIỆU SEED THÀNH CÔNG 100%!';
    PRINT N'======================================================================';
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    DECLARE @ErrMsg NVARCHAR(4000) = ERROR_MESSAGE();
    RAISERROR(@ErrMsg, 16, 1);
END CATCH;
