-- ======================================================================================
-- SCRIPT RESET & SEED DATA CHUẨN V2 — GIÁ THỰC TẾ + TÀI KHOẢN TEST QUÁ HẠN (ThreeKnightStorage)
-- Chạy được trực tiếp trên LocalDB, Azure SQL hoặc Somee SQL Server (SSMS)
-- mà không cần quyền DROP DATABASE ở mức server-level.
--
-- Nội dung bản V2:
-- 1. Hai cơ sở hoạt động:
--    - HCM-TD (Thủ Đức - TP. Hồ Chí Minh)
--    - HN-CG  (Cầu Giấy - TP. Hà Nội)
-- 2. Đúng 20 ô kho mỗi cơ sở (A-101..A-110, B-101..B-110), tổng 40 ô kho có sơ đồ vị trí.
-- 3. Bảng giá thực tế (VNĐ/tháng) cho đầy đủ 8 loại kho + khung giá price_ranges hợp lệ:
--    - MINI-DRY   (1 m2)  : 450.000đ (HCM) / 420.000đ (HN)
--    - S-DRY      (3 m2)  : 900.000đ (HCM) / 850.000đ (HN)
--    - M-DRY      (6 m2)  : 1.500.000đ (HCM) / 1.400.000đ (HN)
--    - S-SEAFOOD  (3 m2)  : 1.750.000đ (HCM) / 1.650.000đ (HN)
--    - M-WARM     (6 m2)  : 2.100.000đ (HCM) / 2.000.000đ (HN)
--    - M-SEAFOOD  (6 m2)  : 2.300.000đ (HCM) / 2.200.000đ (HN)
--    - L-WARM     (10 m2) : 3.100.000đ (HCM) / 2.950.000đ (HN)
--    - XL-CLIMATE (16 m2) : 4.500.000đ (HCM) / 4.300.000đ (HN)
--    - Giá cơ bản pricing_configs: 250.000đ / m2; phí phạt trễ hạn: 50.000đ / ngày.
-- 4. Đầy đủ 5 role & 8 tài khoản mẫu (TẤT CẢ MẬT KHẨU ĐỀU LÀ: 1):
--    - admin@gmail.com       (System Administrator — quản trị user, role, audit)
--    - operations@gmail.com  (Business Operations Manager — quản lý vận hành, giá, phí, chính sách)
--    - manager@gmail.com     (Facility Manager — cơ sở Thủ Đức)
--    - manager1@gmail.com    (Facility Manager — cơ sở Cầu Giấy)
--    - staff@gmail.com       (Facility Staff — cơ sở Thủ Đức, đã check-in ca trực hôm nay)
--    - staff1@gmail.com      (Facility Staff — cơ sở Cầu Giấy, đã check-in ca trực hôm nay)
--    - customer@gmail.com    (Storage Customer — tài khoản sạch để test đặt kho mới bình thường)
--    - overdue@gmail.com     (Storage Customer — tài khoản chuyên TEST QUÁ HẠN THANH TOÁN):
--        * Ô A-101 (Thủ Đức, AGR-HCM-OVERDUE-01): Quá hạn 5 ngày (status='overdue'), nợ 950.000đ,
--          PIN 123456 bị tạm khóa ('suspended') -> test thanh toán/gia hạn để tự động mở lại PIN.
--        * Ô A-102 (Thủ Đức, AGR-HCM-OVERDUE-02): Quá hạn 35 ngày (status='defaulted'), nợ 1.150.000đ,
--          hồ sơ nợ 'termination_started', PIN 654321 bị khóa -> test Manager thanh lý hợp đồng (Liquidate).
-- ======================================================================================

-- Lưu ý: Nếu chạy trên Azure SQL / Somee không cho phép lệnh USE, hãy chọn sẵn DB rồi bỏ dòng USE dưới đây.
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

    UPDATE [core].[facilities]
    SET [code] = 'HCM-TD',
        [name] = N'Kho Thủ Đức - Three Knight Storage Hồ Chí Minh',
        [address_line] = N'01 Võ Văn Ngân',
        [ward] = N'Linh Chiểu',
        [district] = N'Thủ Đức',
        [city] = N'Hồ Chí Minh',
        [status] = 'active',
        [updated_at] = SYSUTCDATETIME()
    WHERE [id] = @FacTD;

    UPDATE [core].[facilities]
    SET [code] = 'HN-CG',
        [name] = N'Kho Cầu Giấy - Three Knight Storage Hà Nội',
        [address_line] = N'88 Cầu Giấy',
        [ward] = N'Quan Hoa',
        [district] = N'Cầu Giấy',
        [city] = N'Hà Nội',
        [status] = 'active',
        [updated_at] = SYSUTCDATETIME()
    WHERE [id] = @FacCG;

    UPDATE [core].[facilities]
    SET [status] = 'inactive',
        [updated_at] = SYSUTCDATETIME()
    WHERE [id] NOT IN (@FacTD, @FacCG);

    PRINT N'>>> 4. Thiết lập khung giá price_ranges & biểu giá thực tế facility_rates...';
    -- Xóa sạch biểu giá cũ (tránh tồn dư giá test 1.000đ - 2.000đ hoặc khoảng ngày chồng chéo)
    DELETE FROM [core].[facility_rates];
    DELETE FROM [core].[price_ranges];

    -- Khung giá sàn–trần thực tế theo từng loại kho
    INSERT INTO [core].[price_ranges] ([unit_type_id], [min_monthly_rate], [max_monthly_rate], [valid_from], [valid_to], [created_at])
    SELECT
        ut.[id],
        CASE ut.[id]
            WHEN 6 THEN  350000.00 -- MINI-DRY   (1 m2)
            WHEN 1 THEN  700000.00 -- S-DRY      (3 m2)
            WHEN 2 THEN 1200000.00 -- M-DRY      (6 m2)
            WHEN 7 THEN 1200000.00 -- S-SEAFOOD  (3 m2)
            WHEN 8 THEN 1500000.00 -- M-WARM     (6 m2)
            WHEN 3 THEN 1700000.00 -- M-SEAFOOD  (6 m2)
            WHEN 4 THEN 2400000.00 -- L-WARM     (10 m2)
            WHEN 5 THEN 3500000.00 -- XL-CLIMATE (16 m2)
            ELSE         700000.00
        END AS min_monthly_rate,
        CASE ut.[id]
            WHEN 6 THEN  700000.00
            WHEN 1 THEN 1300000.00
            WHEN 2 THEN 2200000.00
            WHEN 7 THEN 2400000.00
            WHEN 8 THEN 2800000.00
            WHEN 3 THEN 3000000.00
            WHEN 4 THEN 4200000.00
            WHEN 5 THEN 6000000.00
            ELSE        3000000.00
        END AS max_monthly_rate,
        CONVERT(date, '2026-01-01', 23),
        NULL,
        SYSUTCDATETIME()
    FROM [core].[unit_types] ut
    WHERE ut.[is_active] = 1;

    -- Biểu giá thực tế đang công bố cho cả 2 cơ sở (HCM-TD và HN-CG)
    INSERT INTO [core].[facility_rates] (
        [facility_id], [unit_type_id], [monthly_rate], [deposit_amount],
        [booking_fee], [valid_from], [valid_to], [created_at]
    )
    SELECT
        f.facility_id,
        ut.[id],
        CASE
            WHEN f.facility_id = @FacTD THEN
                CASE ut.[id]
                    WHEN 6 THEN  450000.00 -- MINI-DRY   (1 m2)
                    WHEN 1 THEN  900000.00 -- S-DRY      (3 m2)
                    WHEN 2 THEN 1500000.00 -- M-DRY      (6 m2)
                    WHEN 7 THEN 1750000.00 -- S-SEAFOOD  (3 m2)
                    WHEN 8 THEN 2100000.00 -- M-WARM     (6 m2)
                    WHEN 3 THEN 2300000.00 -- M-SEAFOOD  (6 m2)
                    WHEN 4 THEN 3100000.00 -- L-WARM     (10 m2)
                    WHEN 5 THEN 4500000.00 -- XL-CLIMATE (16 m2)
                    ELSE        1200000.00
                END
            ELSE
                CASE ut.[id]
                    WHEN 6 THEN  420000.00 -- MINI-DRY   (1 m2)
                    WHEN 1 THEN  850000.00 -- S-DRY      (3 m2)
                    WHEN 2 THEN 1400000.00 -- M-DRY      (6 m2)
                    WHEN 7 THEN 1650000.00 -- S-SEAFOOD  (3 m2)
                    WHEN 8 THEN 2000000.00 -- M-WARM     (6 m2)
                    WHEN 3 THEN 2200000.00 -- M-SEAFOOD  (6 m2)
                    WHEN 4 THEN 2950000.00 -- L-WARM     (10 m2)
                    WHEN 5 THEN 4300000.00 -- XL-CLIMATE (16 m2)
                    ELSE        1100000.00
                END
        END AS monthly_rate,
        CASE
            WHEN f.facility_id = @FacTD THEN
                CASE ut.[id]
                    WHEN 6 THEN  450000.00
                    WHEN 1 THEN  900000.00
                    WHEN 2 THEN 1500000.00
                    WHEN 7 THEN 1750000.00
                    WHEN 8 THEN 2100000.00
                    WHEN 3 THEN 2300000.00
                    WHEN 4 THEN 3100000.00
                    WHEN 5 THEN 4500000.00
                    ELSE        1200000.00
                END
            ELSE
                CASE ut.[id]
                    WHEN 6 THEN  420000.00
                    WHEN 1 THEN  850000.00
                    WHEN 2 THEN 1400000.00
                    WHEN 7 THEN 1650000.00
                    WHEN 8 THEN 2000000.00
                    WHEN 3 THEN 2200000.00
                    WHEN 4 THEN 2950000.00
                    WHEN 5 THEN 4300000.00
                    ELSE        1100000.00
                END
        END AS deposit_amount,
        CASE ut.[id]
            WHEN 6 THEN  50000.00
            WHEN 1 THEN  50000.00
            WHEN 2 THEN  50000.00
            WHEN 7 THEN  75000.00
            WHEN 8 THEN  75000.00
            WHEN 3 THEN  75000.00
            WHEN 4 THEN 100000.00
            WHEN 5 THEN 100000.00
            ELSE         50000.00
        END AS booking_fee,
        CONVERT(date, '2026-01-01', 23),
        NULL,
        SYSUTCDATETIME()
    FROM (VALUES (@FacTD), (@FacCG)) AS f(facility_id)
    CROSS JOIN [core].[unit_types] ut
    WHERE ut.[is_active] = 1;

    PRINT N'>>> 5. Chuẩn hóa đúng 20 ô kho mỗi cơ sở (A-101..A-110, B-101..B-110) với giá thực tế...';
    UPDATE [core].[storage_units]
    SET [is_listed] = 0,
        [updated_at] = SYSUTCDATETIME()
    WHERE [facility_id] NOT IN (@FacTD, @FacCG);

    DELETE FROM [core].[unit_map_positions]
    WHERE [unit_id] IN (
        SELECT id FROM [core].[storage_units]
        WHERE [facility_id] IN (@FacTD, @FacCG) AND [unit_code] NOT LIKE 'A-%' AND [unit_code] NOT LIKE 'B-%'
    );
    DELETE FROM [core].[storage_units]
    WHERE [facility_id] IN (@FacTD, @FacCG) AND [unit_code] NOT LIKE 'A-%' AND [unit_code] NOT LIKE 'B-%';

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
        [map_x] DECIMAL(10,2),
        [map_y] DECIMAL(10,2),
        [map_width] DECIMAL(10,2),
        [map_height] DECIMAL(10,2)
    );

    INSERT INTO @UnitTemplate
    VALUES
    -- ZONE A (A-101 -> A-110)
    (N'A-101', N'A', 1, N'S-DRY',     N'Kho hàng khô',            1.50, 2.00, 2.50,  3.00, 250000.00,       0.00,   5.00,  5.00, 22.00, 16.00),
    (N'A-102', N'A', 1, N'S-DRY',     N'Kho hàng khô',            1.50, 2.00, 2.50,  3.00, 250000.00,       0.00,  32.00,  5.00, 22.00, 16.00),
    (N'A-103', N'A', 6, N'MINI-DRY',  N'Kho hàng khô',            1.00, 1.00, 1.20,  1.00, 250000.00,       0.00,  59.00,  5.00, 22.00, 16.00),
    (N'A-104', N'A', 6, N'MINI-DRY',  N'Kho hàng khô',            1.00, 1.00, 1.20,  1.00, 250000.00,       0.00,  86.00,  5.00, 22.00, 16.00),
    (N'A-105', N'A', 2, N'M-DRY',     N'Kho hàng khô',            2.00, 3.00, 2.50,  6.00, 250000.00,       0.00, 113.00,  5.00, 22.00, 16.00),
    (N'A-106', N'A', 2, N'M-DRY',     N'Kho hàng khô',            2.00, 3.00, 2.50,  6.00, 250000.00,       0.00,   5.00, 35.00, 22.00, 16.00),
    (N'A-107', N'A', 7, N'S-SEAFOOD', N'Kho lạnh / Thủy hải sản', 1.50, 2.00, 2.50,  3.00, 250000.00, 1000000.00,  32.00, 35.00, 22.00, 16.00),
    (N'A-108', N'A', 7, N'S-SEAFOOD', N'Kho lạnh / Thủy hải sản', 1.50, 2.00, 2.50,  3.00, 250000.00, 1000000.00,  59.00, 35.00, 22.00, 16.00),
    (N'A-109', N'A', 8, N'M-WARM',    N'Kho sưởi ấm',             2.00, 3.00, 2.50,  6.00, 250000.00,  800000.00,  86.00, 35.00, 22.00, 16.00),
    (N'A-110', N'A', 8, N'M-WARM',    N'Kho sưởi ấm',             2.00, 3.00, 2.50,  6.00, 250000.00,  800000.00, 113.00, 35.00, 22.00, 16.00),

    -- ZONE B (B-101 -> B-110)
    (N'B-101', N'B', 1, N'S-DRY',      N'Kho hàng khô',            1.50, 2.00, 2.50,  3.00, 250000.00,       0.00,   5.00,  5.00, 22.00, 16.00),
    (N'B-102', N'B', 1, N'S-DRY',      N'Kho hàng khô',            1.50, 2.00, 2.50,  3.00, 250000.00,       0.00,  32.00,  5.00, 22.00, 16.00),
    (N'B-103', N'B', 2, N'M-DRY',      N'Kho hàng khô',            2.00, 3.00, 2.50,  6.00, 250000.00,       0.00,  59.00,  5.00, 22.00, 16.00),
    (N'B-104', N'B', 2, N'M-DRY',      N'Kho hàng khô',            2.00, 3.00, 2.50,  6.00, 250000.00,       0.00,  86.00,  5.00, 22.00, 16.00),
    (N'B-105', N'B', 3, N'M-SEAFOOD',  N'Kho lạnh / Thủy hải sản', 2.00, 3.00, 2.50,  6.00, 250000.00, 1000000.00, 113.00,  5.00, 22.00, 16.00),
    (N'B-106', N'B', 7, N'S-SEAFOOD',  N'Kho lạnh / Thủy hải sản', 1.50, 2.00, 2.50,  3.00, 250000.00, 1000000.00,   5.00, 35.00, 22.00, 16.00),
    (N'B-107', N'B', 4, N'L-WARM',     N'Kho sưởi ấm',             2.50, 4.00, 2.80, 10.00, 250000.00,  800000.00,  32.00, 35.00, 22.00, 16.00),
    (N'B-108', N'B', 8, N'M-WARM',     N'Kho sưởi ấm',             2.00, 3.00, 2.50,  6.00, 250000.00,  800000.00,  59.00, 35.00, 22.00, 16.00),
    (N'B-109', N'B', 5, N'XL-CLIMATE', N'Kho mát điều hòa',        4.00, 4.00, 3.00, 16.00, 250000.00,  500000.00,  86.00, 35.00, 22.00, 16.00),
    (N'B-110', N'B', 5, N'XL-CLIMATE', N'Kho mát điều hòa',        4.00, 4.00, 3.00, 16.00, 250000.00,  500000.00, 113.00, 35.00, 22.00, 16.00);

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
            fr.monthly_rate AS custom_monthly_rate,
            u.storage_category + N' (' + CAST(u.area_m2 AS NVARCHAR(10)) + N' m2)' AS notes,
            -- Ô A-101 và A-102 tại Thủ Đức thuộc 2 hợp đồng quá hạn của tài khoản overdue@gmail.com
            CASE
                WHEN f.fac_id = @FacTD AND u.unit_code IN (N'A-101', N'A-102') THEN 'occupied'
                ELSE 'available'
            END AS physical_status,
            1 AS is_listed
        FROM (SELECT @FacTD AS fac_id UNION SELECT @FacCG) f
        CROSS JOIN @UnitTemplate u
        JOIN @FacilityZones z ON z.facility_id = f.fac_id AND z.zone_label = u.zone_label
        JOIN [core].[facility_rates] fr
          ON fr.facility_id = f.fac_id
         AND fr.unit_type_id = u.unit_type_id
         AND fr.valid_to IS NULL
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

    PRINT N'>>> 6. Tạo/Cập nhật đầy đủ 8 tài khoản test (MẬT KHẨU = 1)...';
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
    END;

    -- 6.0. BUSINESS OPERATIONS MANAGER (operations@gmail.com)
    IF NOT EXISTS (SELECT 1 FROM [core].[users] WHERE [email] = 'operations@gmail.com')
        INSERT INTO [core].[users] ([email], [phone_number], [password_hash], [status], [created_at], [updated_at])
        VALUES ('operations@gmail.com', '0909000006', @PasswordHash, 'active', SYSUTCDATETIME(), SYSUTCDATETIME());
    ELSE
        UPDATE [core].[users] SET [phone_number] = '0909000006', [password_hash] = @PasswordHash, [status] = 'active', [updated_at] = SYSUTCDATETIME()
        WHERE [email] = 'operations@gmail.com';

    DECLARE @OpsId BIGINT = (SELECT [id] FROM [core].[users] WHERE [email] = 'operations@gmail.com');
    DELETE FROM [core].[user_roles] WHERE [user_id] = @OpsId;
    INSERT INTO [core].[user_roles] ([user_id], [role_id]) VALUES (@OpsId, @RoleOpsId);
    IF NOT EXISTS (SELECT 1 FROM [core].[employee_profiles] WHERE [user_id] = @OpsId)
        INSERT INTO [core].[employee_profiles] ([user_id], [employee_code], [full_name], [hire_date], [employment_status], [created_at], [updated_at])
        VALUES (@OpsId, 'OPS-001', N'Nguyễn Văn Vận Hành', '2026-01-01', 'active', SYSUTCDATETIME(), SYSUTCDATETIME());
    ELSE
        UPDATE [core].[employee_profiles] SET [full_name] = N'Nguyễn Văn Vận Hành', [employment_status] = 'active' WHERE [user_id] = @OpsId;

    -- 6.1. SYSTEM ADMINISTRATOR (admin@gmail.com)
    IF NOT EXISTS (SELECT 1 FROM [core].[users] WHERE [email] = 'admin@gmail.com')
        INSERT INTO [core].[users] ([email], [phone_number], [password_hash], [status], [created_at], [updated_at])
        VALUES ('admin@gmail.com', '0909000001', @PasswordHash, 'active', SYSUTCDATETIME(), SYSUTCDATETIME());
    ELSE
        UPDATE [core].[users] SET [password_hash] = @PasswordHash, [status] = 'active', [updated_at] = SYSUTCDATETIME()
        WHERE [email] = 'admin@gmail.com';

    DECLARE @AdminId BIGINT = (SELECT [id] FROM [core].[users] WHERE [email] = 'admin@gmail.com');
    DELETE FROM [core].[user_roles] WHERE [user_id] = @AdminId;
    INSERT INTO [core].[user_roles] ([user_id], [role_id]) VALUES (@AdminId, @RoleAdminId);
    IF NOT EXISTS (SELECT 1 FROM [core].[employee_profiles] WHERE [user_id] = @AdminId)
        INSERT INTO [core].[employee_profiles] ([user_id], [employee_code], [full_name], [hire_date], [employment_status], [created_at], [updated_at])
        VALUES (@AdminId, 'ADM-001', N'Lê Hoàng Long', '2026-01-01', 'active', SYSUTCDATETIME(), SYSUTCDATETIME());
    ELSE
        UPDATE [core].[employee_profiles] SET [full_name] = N'Lê Hoàng Long', [employment_status] = 'active' WHERE [user_id] = @AdminId;

    -- 6.2. MANAGER THỦ ĐỨC (manager@gmail.com)
    IF NOT EXISTS (SELECT 1 FROM [core].[users] WHERE [email] = 'manager@gmail.com')
        INSERT INTO [core].[users] ([email], [phone_number], [password_hash], [status], [created_at], [updated_at])
        VALUES ('manager@gmail.com', '0909000002', @PasswordHash, 'active', SYSUTCDATETIME(), SYSUTCDATETIME());
    ELSE
        UPDATE [core].[users] SET [password_hash] = @PasswordHash, [status] = 'active', [updated_at] = SYSUTCDATETIME()
        WHERE [email] = 'manager@gmail.com';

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

    -- 6.3. MANAGER CẦU GIẤY (manager1@gmail.com)
    IF NOT EXISTS (SELECT 1 FROM [core].[users] WHERE [email] = 'manager1@gmail.com')
        INSERT INTO [core].[users] ([email], [phone_number], [password_hash], [status], [created_at], [updated_at])
        VALUES ('manager1@gmail.com', '0909000004', @PasswordHash, 'active', SYSUTCDATETIME(), SYSUTCDATETIME());
    ELSE
        UPDATE [core].[users] SET [password_hash] = @PasswordHash, [status] = 'active', [updated_at] = SYSUTCDATETIME()
        WHERE [email] = 'manager1@gmail.com';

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

    -- 6.4. STAFF THỦ ĐỨC (staff@gmail.com)
    IF NOT EXISTS (SELECT 1 FROM [core].[users] WHERE [email] = 'staff@gmail.com')
        INSERT INTO [core].[users] ([email], [phone_number], [password_hash], [status], [created_at], [updated_at])
        VALUES ('staff@gmail.com', '0909000003', @PasswordHash, 'active', SYSUTCDATETIME(), SYSUTCDATETIME());
    ELSE
        UPDATE [core].[users] SET [password_hash] = @PasswordHash, [status] = 'active', [updated_at] = SYSUTCDATETIME()
        WHERE [email] = 'staff@gmail.com';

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

    -- 6.5. STAFF CẦU GIẤY (staff1@gmail.com)
    IF NOT EXISTS (SELECT 1 FROM [core].[users] WHERE [email] = 'staff1@gmail.com')
        INSERT INTO [core].[users] ([email], [phone_number], [password_hash], [status], [created_at], [updated_at])
        VALUES ('staff1@gmail.com', '0909000005', @PasswordHash, 'active', SYSUTCDATETIME(), SYSUTCDATETIME());
    ELSE
        UPDATE [core].[users] SET [password_hash] = @PasswordHash, [status] = 'active', [updated_at] = SYSUTCDATETIME()
        WHERE [email] = 'staff1@gmail.com';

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

    -- 6.6. CUSTOMER SẠCH (customer@gmail.com) — dùng để test đặt kho mới bình thường
    IF NOT EXISTS (SELECT 1 FROM [core].[users] WHERE [email] = 'customer@gmail.com')
        INSERT INTO [core].[users] ([email], [phone_number], [password_hash], [status], [created_at], [updated_at])
        VALUES ('customer@gmail.com', '0901234567', @PasswordHash, 'active', SYSUTCDATETIME(), SYSUTCDATETIME());
    ELSE
        UPDATE [core].[users] SET [password_hash] = @PasswordHash, [status] = 'active', [updated_at] = SYSUTCDATETIME()
        WHERE [email] = 'customer@gmail.com';

    DECLARE @CustomerId BIGINT = (SELECT [id] FROM [core].[users] WHERE [email] = 'customer@gmail.com');
    DELETE FROM [core].[user_roles] WHERE [user_id] = @CustomerId;
    INSERT INTO [core].[user_roles] ([user_id], [role_id]) VALUES (@CustomerId, @RoleCustomerId);
    IF NOT EXISTS (SELECT 1 FROM [core].[customer_profiles] WHERE [user_id] = @CustomerId)
        INSERT INTO [core].[customer_profiles] ([user_id], [full_name], [identity_number], [address], [created_at], [updated_at])
        VALUES (@CustomerId, N'Võ Thái Hoàng Khôi', '079123456789', N'Thành phố Thủ Đức, TP. Hồ Chí Minh', SYSUTCDATETIME(), SYSUTCDATETIME());
    ELSE
        UPDATE [core].[customer_profiles]
        SET [full_name] = N'Võ Thái Hoàng Khôi', [identity_number] = '079123456789', [address] = N'Thành phố Thủ Đức, TP. Hồ Chí Minh'
        WHERE [user_id] = @CustomerId;

    -- 6.7. CUSTOMER QUÁ HẠN THANH TOÁN (overdue@gmail.com) — chuyên dùng test Flow 6 quá hạn & thanh lý
    IF NOT EXISTS (SELECT 1 FROM [core].[users] WHERE [email] = 'overdue@gmail.com')
        INSERT INTO [core].[users] ([email], [phone_number], [password_hash], [status], [created_at], [updated_at])
        VALUES ('overdue@gmail.com', '0908889999', @PasswordHash, 'active', SYSUTCDATETIME(), SYSUTCDATETIME());
    ELSE
        UPDATE [core].[users] SET [phone_number] = '0908889999', [password_hash] = @PasswordHash, [status] = 'active', [updated_at] = SYSUTCDATETIME()
        WHERE [email] = 'overdue@gmail.com';

    DECLARE @OverdueCustomerId BIGINT = (SELECT [id] FROM [core].[users] WHERE [email] = 'overdue@gmail.com');
    DELETE FROM [core].[user_roles] WHERE [user_id] = @OverdueCustomerId;
    INSERT INTO [core].[user_roles] ([user_id], [role_id]) VALUES (@OverdueCustomerId, @RoleCustomerId);
    IF NOT EXISTS (SELECT 1 FROM [core].[customer_profiles] WHERE [user_id] = @OverdueCustomerId)
        INSERT INTO [core].[customer_profiles] ([user_id], [full_name], [identity_number], [address], [created_at], [updated_at])
        VALUES (@OverdueCustomerId, N'Trần Quốc Bảo (Khách Quá Hạn)', '079999888777', N'Quận Bình Thạnh, TP. Hồ Chí Minh', SYSUTCDATETIME(), SYSUTCDATETIME());
    ELSE
        UPDATE [core].[customer_profiles]
        SET [full_name] = N'Trần Quốc Bảo (Khách Quá Hạn)', [identity_number] = '079999888777', [address] = N'Quận Bình Thạnh, TP. Hồ Chí Minh'
        WHERE [user_id] = @OverdueCustomerId;

    -- Đồng bộ luôn tài khoản yu9696000@gmail.com (nếu có)
    IF EXISTS (SELECT 1 FROM [core].[users] WHERE [email] = 'yu9696000@gmail.com')
    BEGIN
        UPDATE [core].[users] SET [password_hash] = @PasswordHash, [status] = 'active' WHERE [email] = 'yu9696000@gmail.com';
        DECLARE @YuId BIGINT = (SELECT [id] FROM [core].[users] WHERE [email] = 'yu9696000@gmail.com');
        DELETE FROM [core].[user_roles] WHERE [user_id] = @YuId;
        INSERT INTO [core].[user_roles] ([user_id], [role_id]) VALUES (@YuId, @RoleCustomerId);
    END;

    PRINT N'>>> 7. Tạo 2 kịch bản QUÁ HẠN THANH TOÁN cho tài khoản overdue@gmail.com...';
    DECLARE @Today DATE = CAST(GETDATE() AS DATE);
    DECLARE @Yesterday DATE = DATEADD(DAY, -1, @Today);
    DECLARE @FacRateTD_UT1 BIGINT = (SELECT TOP 1 id FROM [core].[facility_rates] WHERE facility_id = @FacTD AND unit_type_id = 1 AND valid_to IS NULL);
    DECLARE @PolicyRentalId BIGINT = (SELECT TOP 1 id FROM [core].[policy_versions] WHERE policy_type = 'rental_terms' ORDER BY id ASC);
    IF @PolicyRentalId IS NULL SET @PolicyRentalId = 1;

    -- ==================================================================================
    -- KỊCH BẢN 7A: Ô A-101 (Thủ Đức) — Quá hạn 5 ngày (status='overdue', PIN 'suspended')
    -- Dùng test: Customer xem cảnh báo, thử mở PIN bị chặn, thanh toán/gia hạn để mở lại PIN
    --            Staff xem tab Quá hạn; Manager xem hồ sơ nợ & ghi hành động nhắc nợ.
    -- ==================================================================================
    DECLARE @EndDate1 DATE = DATEADD(DAY, -5, @Today);
    DECLARE @StartDate1 DATE = DATEADD(MONTH, -1, @EndDate1);
    DECLARE @UnitA101_TD BIGINT = (SELECT TOP 1 id FROM [core].[storage_units] WHERE facility_id = @FacTD AND unit_code = N'A-101');

    INSERT INTO [core].[reservations] (
        [reservation_code], [customer_id], [facility_id], [unit_type_id], [facility_rate_id],
        [start_date], [end_date], [monthly_rate_snapshot], [deposit_snapshot], [booking_fee_snapshot],
        [discount_snapshot], [quoted_total], [hold_until], [status], [confirmed_at], [created_at], [updated_at]
    )
    VALUES (
        'RES-HCM-OVERDUE-01', @OverdueCustomerId, @FacTD, 1, @FacRateTD_UT1,
        @StartDate1, @EndDate1, 900000.00, 900000.00, 50000.00,
        0.00, 1850000.00, DATEADD(MINUTE, 15, CAST(@StartDate1 AS DATETIME2)), 'converted',
        CAST(@StartDate1 AS DATETIME2), CAST(@StartDate1 AS DATETIME2), CAST(@StartDate1 AS DATETIME2)
    );
    DECLARE @Res1Id BIGINT = SCOPE_IDENTITY();

    INSERT INTO [core].[rental_agreements] (
        [agreement_no], [reservation_id], [customer_id], [facility_id], [policy_version_id],
        [start_date], [end_date], [monthly_rate_snapshot], [deposit_snapshot], [deposit_balance],
        [status], [signed_at], [checked_in_at], [created_at], [updated_at]
    )
    VALUES (
        'AGR-HCM-OVERDUE-01', @Res1Id, @OverdueCustomerId, @FacTD, @PolicyRentalId,
        @StartDate1, @EndDate1, 900000.00, 900000.00, 900000.00,
        'overdue', CAST(@StartDate1 AS DATETIME2), CAST(@StartDate1 AS DATETIME2),
        CAST(@StartDate1 AS DATETIME2), SYSUTCDATETIME()
    );
    DECLARE @Agr1Id BIGINT = SCOPE_IDENTITY();

    INSERT INTO [core].[unit_allocations] (
        [storage_unit_id], [agreement_id], [allocation_kind],
        [allocation_start_date], [allocation_end_date], [status],
        [assigned_by], [created_at]
    )
    VALUES (@UnitA101_TD, @Agr1Id, 'rental', @StartDate1, @EndDate1, 'active', @StaffId, CAST(@StartDate1 AS DATETIME2));

    INSERT INTO [core].[access_credentials] (
        [agreement_id], [credential_type], [secret_digest], [display_hint],
        [status], [issued_at], [issued_by], [created_at]
    )
    VALUES (@Agr1Id, 'pin', '123456', '123456', 'suspended', CAST(@StartDate1 AS DATETIME2), @StaffId, CAST(@StartDate1 AS DATETIME2));

    -- Hóa đơn 1 (kỳ đầu + cọc + phí giữ chỗ): ĐÃ THANH TOÁN
    INSERT INTO [core].[invoices] (
        [invoice_no], [customer_id], [agreement_id], [billing_period],
        [issue_date], [due_date], [currency], [subtotal_amount], [discount_amount], [tax_amount],
        [total_amount], [paid_amount], [status], [opened_at], [created_at], [updated_at]
    )
    VALUES (
        'INV-INIT-OVERDUE-01', @OverdueCustomerId, @Agr1Id, 'INITIAL_PERIOD',
        @StartDate1, @StartDate1, 'VND', 1850000.00, 0.00, 0.00,
        1850000.00, 1850000.00, 'paid', CAST(@StartDate1 AS DATETIME2), CAST(@StartDate1 AS DATETIME2), CAST(@StartDate1 AS DATETIME2)
    );
    DECLARE @Inv1InitId BIGINT = SCOPE_IDENTITY();

    INSERT INTO [core].[invoice_lines] ([invoice_id], [line_type], [description], [quantity], [unit_price])
    VALUES
        (@Inv1InitId, 'rent', N'Tiền thuê tháng đầu ô kho A-101 (Small Dry 3 m2)', 1, 900000.00),
        (@Inv1InitId, 'deposit', N'Tiền cọc bảo đảm ô kho A-101', 1, 900000.00),
        (@Inv1InitId, 'booking_fee', N'Phí đặt giữ chỗ ô kho A-101', 1, 50000.00);

    INSERT INTO [core].[payments] (
        [customer_id], [target_invoice_id], [amount], [currency],
        [method], [provider], [provider_transaction_id], [idempotency_key],
        [status], [paid_at], [created_at], [updated_at]
    )
    VALUES (
        @OverdueCustomerId, @Inv1InitId, 1850000.00, 'VND',
        'payos', 'PayOS', 'PAY-INIT-OVD-01', 'IDEMP-INIT-OVD-01',
        'succeeded', CAST(@StartDate1 AS DATETIME2), CAST(@StartDate1 AS DATETIME2), CAST(@StartDate1 AS DATETIME2)
    );
    DECLARE @Pay1Id BIGINT = SCOPE_IDENTITY();
    INSERT INTO [core].[payment_allocations] ([payment_id], [invoice_id], [allocated_amount], [allocated_at])
    VALUES (@Pay1Id, @Inv1InitId, 1850000.00, CAST(@StartDate1 AS DATETIME2));

    -- Hóa đơn 2 (gia hạn quá hạn 5 ngày): 900.000đ tiền thuê + 50.000đ phí phạt trễ hạn = 950.000đ
    DECLARE @AutoPeriod1 NVARCHAR(64) = N'AUTO-RNW-' + FORMAT(@EndDate1, 'yyyyMMdd');
    INSERT INTO [core].[invoices] (
        [invoice_no], [customer_id], [agreement_id], [billing_period],
        [issue_date], [due_date], [currency], [subtotal_amount], [discount_amount], [tax_amount],
        [total_amount], [paid_amount], [status], [opened_at], [created_at], [updated_at]
    )
    VALUES (
        'INV-RENEW-OVERDUE-01', @OverdueCustomerId, @Agr1Id, @AutoPeriod1,
        DATEADD(DAY, -7, @EndDate1), @EndDate1, 'VND', 950000.00, 0.00, 0.00,
        950000.00, 0.00, 'overdue', CAST(DATEADD(DAY, -7, @EndDate1) AS DATETIME2), CAST(DATEADD(DAY, -7, @EndDate1) AS DATETIME2), SYSUTCDATETIME()
    );
    DECLARE @Inv1OvdId BIGINT = SCOPE_IDENTITY();

    INSERT INTO [core].[invoice_lines] ([invoice_id], [line_type], [description], [quantity], [unit_price], [metadata])
    VALUES
        (@Inv1OvdId, 'rent', N'Gia hạn tự động kỳ tiếp theo cho hợp đồng #AGR-HCM-OVERDUE-01', 1, 900000.00, N'{}'),
        (@Inv1OvdId, 'late_fee', N'Phí phạt quá hạn ngày ' + CONVERT(NVARCHAR(10), @Yesterday, 23) + N' (HĐ #AGR-HCM-OVERDUE-01)', 1, 50000.00,
         N'{"feeDate":"' + CONVERT(NVARCHAR(10), @Yesterday, 23) + N'","feeRuleCode":"LATE_FEE_DAILY_DEFAULT","system":true}');

    INSERT INTO [core].[delinquency_cases] (
        [agreement_id], [invoice_id], [status], [opened_at], [grace_ends_at], [outstanding_snapshot], [notes]
    )
    VALUES (
        @Agr1Id, @Inv1OvdId, 'delinquent',
        CAST(DATEADD(DAY, 1, @EndDate1) AS DATETIME2),
        CAST(DATEADD(DAY, 1, @EndDate1) AS DATETIME2),
        950000.00,
        N'Hợp đồng quá hạn 5 ngày. Đã tạm khóa mã PIN 123456 và áp dụng phí phạt trễ hạn 50.000đ/ngày.'
    );
    DECLARE @Case1Id BIGINT = SCOPE_IDENTITY();

    INSERT INTO [core].[delinquency_actions] ([delinquency_case_id], [action_type], [performed_by], [details], [occurred_at])
    VALUES
        (@Case1Id, 'credential_suspended', NULL, N'{"note":"Tự động tạm khóa PIN do quá hạn thanh toán","suspendedCount":1,"system":true}', CAST(DATEADD(DAY, 1, @EndDate1) AS DATETIME2)),
        (@Case1Id, 'late_fee_added', NULL, N'{"feeDate":"' + CONVERT(NVARCHAR(10), @Yesterday, 23) + N'","amount":50000,"invoiceNo":"INV-RENEW-OVERDUE-01","system":true}', CAST(@Yesterday AS DATETIME2));

    INSERT INTO [core].[notifications] (
        [user_id], [channel], [template_code], [subject], [payload], [status], [scheduled_at], [sent_at], [attempts], [created_at]
    )
    VALUES (
        @OverdueCustomerId, 'in_app', 'AGREEMENT_OVERDUE',
        N'Hợp đồng #AGR-HCM-OVERDUE-01 quá hạn thanh toán',
        N'{"body":"Hợp đồng #AGR-HCM-OVERDUE-01 (ô A-101) đã quá hạn 5 ngày. Mã PIN đã bị tạm khóa; vui lòng thanh toán hoặc gia hạn để mở lại quyền truy cập.","data":{"agreementId":' + CAST(@Agr1Id AS NVARCHAR(20)) + N',"agreementNo":"AGR-HCM-OVERDUE-01","unitCode":"A-101","daysPastDue":5,"amountDue":950000}}',
        'sent', CAST(@Yesterday AS DATETIME2), CAST(@Yesterday AS DATETIME2), 1, CAST(@Yesterday AS DATETIME2)
    );

    -- ==================================================================================
    -- KỊCH BẢN 7B: Ô A-102 (Thủ Đức) — Quá hạn 35 ngày (status='defaulted', termination_started)
    -- Dùng test: Manager xử lý thanh lý hợp đồng (LiquidateAgreement), trừ cọc 900.000đ,
    --            thu hồi vĩnh viễn PIN và chuyển ô kho sang pending_inspection.
    -- ==================================================================================
    DECLARE @EndDate2 DATE = DATEADD(DAY, -35, @Today);
    DECLARE @StartDate2 DATE = DATEADD(MONTH, -1, @EndDate2);
    DECLARE @UnitA102_TD BIGINT = (SELECT TOP 1 id FROM [core].[storage_units] WHERE facility_id = @FacTD AND unit_code = N'A-102');

    INSERT INTO [core].[reservations] (
        [reservation_code], [customer_id], [facility_id], [unit_type_id], [facility_rate_id],
        [start_date], [end_date], [monthly_rate_snapshot], [deposit_snapshot], [booking_fee_snapshot],
        [discount_snapshot], [quoted_total], [hold_until], [status], [confirmed_at], [created_at], [updated_at]
    )
    VALUES (
        'RES-HCM-OVERDUE-02', @OverdueCustomerId, @FacTD, 1, @FacRateTD_UT1,
        @StartDate2, @EndDate2, 900000.00, 900000.00, 50000.00,
        0.00, 1850000.00, DATEADD(MINUTE, 15, CAST(@StartDate2 AS DATETIME2)), 'converted',
        CAST(@StartDate2 AS DATETIME2), CAST(@StartDate2 AS DATETIME2), CAST(@StartDate2 AS DATETIME2)
    );
    DECLARE @Res2Id BIGINT = SCOPE_IDENTITY();

    INSERT INTO [core].[rental_agreements] (
        [agreement_no], [reservation_id], [customer_id], [facility_id], [policy_version_id],
        [start_date], [end_date], [monthly_rate_snapshot], [deposit_snapshot], [deposit_balance],
        [status], [signed_at], [checked_in_at], [created_at], [updated_at]
    )
    VALUES (
        'AGR-HCM-OVERDUE-02', @Res2Id, @OverdueCustomerId, @FacTD, @PolicyRentalId,
        @StartDate2, @EndDate2, 900000.00, 900000.00, 900000.00,
        'defaulted', CAST(@StartDate2 AS DATETIME2), CAST(@StartDate2 AS DATETIME2),
        CAST(@StartDate2 AS DATETIME2), SYSUTCDATETIME()
    );
    DECLARE @Agr2Id BIGINT = SCOPE_IDENTITY();

    INSERT INTO [core].[unit_allocations] (
        [storage_unit_id], [agreement_id], [allocation_kind],
        [allocation_start_date], [allocation_end_date], [status],
        [assigned_by], [created_at]
    )
    VALUES (@UnitA102_TD, @Agr2Id, 'rental', @StartDate2, @EndDate2, 'active', @StaffId, CAST(@StartDate2 AS DATETIME2));

    INSERT INTO [core].[access_credentials] (
        [agreement_id], [credential_type], [secret_digest], [display_hint],
        [status], [issued_at], [issued_by], [created_at]
    )
    VALUES (@Agr2Id, 'pin', '654321', '654321', 'suspended', CAST(@StartDate2 AS DATETIME2), @StaffId, CAST(@StartDate2 AS DATETIME2));

    INSERT INTO [core].[invoices] (
        [invoice_no], [customer_id], [agreement_id], [billing_period],
        [issue_date], [due_date], [currency], [subtotal_amount], [discount_amount], [tax_amount],
        [total_amount], [paid_amount], [status], [opened_at], [created_at], [updated_at]
    )
    VALUES (
        'INV-INIT-OVERDUE-02', @OverdueCustomerId, @Agr2Id, 'INITIAL_PERIOD',
        @StartDate2, @StartDate2, 'VND', 1850000.00, 0.00, 0.00,
        1850000.00, 1850000.00, 'paid', CAST(@StartDate2 AS DATETIME2), CAST(@StartDate2 AS DATETIME2), CAST(@StartDate2 AS DATETIME2)
    );
    DECLARE @Inv2InitId BIGINT = SCOPE_IDENTITY();

    INSERT INTO [core].[invoice_lines] ([invoice_id], [line_type], [description], [quantity], [unit_price])
    VALUES
        (@Inv2InitId, 'rent', N'Tiền thuê tháng đầu ô kho A-102 (Small Dry 3 m2)', 1, 900000.00),
        (@Inv2InitId, 'deposit', N'Tiền cọc bảo đảm ô kho A-102', 1, 900000.00),
        (@Inv2InitId, 'booking_fee', N'Phí đặt giữ chỗ ô kho A-102', 1, 50000.00);

    INSERT INTO [core].[payments] (
        [customer_id], [target_invoice_id], [amount], [currency],
        [method], [provider], [provider_transaction_id], [idempotency_key],
        [status], [paid_at], [created_at], [updated_at]
    )
    VALUES (
        @OverdueCustomerId, @Inv2InitId, 1850000.00, 'VND',
        'payos', 'PayOS', 'PAY-INIT-OVD-02', 'IDEMP-INIT-OVD-02',
        'succeeded', CAST(@StartDate2 AS DATETIME2), CAST(@StartDate2 AS DATETIME2), CAST(@StartDate2 AS DATETIME2)
    );
    DECLARE @Pay2Id BIGINT = SCOPE_IDENTITY();
    INSERT INTO [core].[payment_allocations] ([payment_id], [invoice_id], [allocated_amount], [allocated_at])
    VALUES (@Pay2Id, @Inv2InitId, 1850000.00, CAST(@StartDate2 AS DATETIME2));

    DECLARE @AutoPeriod2 NVARCHAR(64) = N'AUTO-OVD-' + FORMAT(@EndDate2, 'yyyyMMdd');
    INSERT INTO [core].[invoices] (
        [invoice_no], [customer_id], [agreement_id], [billing_period],
        [issue_date], [due_date], [currency], [subtotal_amount], [discount_amount], [tax_amount],
        [total_amount], [paid_amount], [status], [opened_at], [created_at], [updated_at]
    )
    VALUES (
        'INV-OVD-DEFAULT-02', @OverdueCustomerId, @Agr2Id, @AutoPeriod2,
        @EndDate2, @EndDate2, 'VND', 1150000.00, 0.00, 0.00,
        1150000.00, 0.00, 'overdue', CAST(@EndDate2 AS DATETIME2), CAST(@EndDate2 AS DATETIME2), SYSUTCDATETIME()
    );
    DECLARE @Inv2OvdId BIGINT = SCOPE_IDENTITY();

    INSERT INTO [core].[invoice_lines] ([invoice_id], [line_type], [description], [quantity], [unit_price], [metadata])
    VALUES
        (@Inv2OvdId, 'rent', N'Gia hạn quá hạn hợp đồng #AGR-HCM-OVERDUE-02 (ô A-102)', 1, 900000.00, N'{}'),
        (@Inv2OvdId, 'late_fee', N'Phí phạt trễ hạn tích lũy (HĐ #AGR-HCM-OVERDUE-02)', 5, 50000.00,
         N'{"feeDate":"' + CONVERT(NVARCHAR(10), @Yesterday, 23) + N'","feeRuleCode":"LATE_FEE_DAILY_DEFAULT","system":true}');

    INSERT INTO [core].[delinquency_cases] (
        [agreement_id], [invoice_id], [status], [opened_at], [grace_ends_at], [outstanding_snapshot], [notes]
    )
    VALUES (
        @Agr2Id, @Inv2OvdId, 'termination_started',
        CAST(DATEADD(DAY, 1, @EndDate2) AS DATETIME2),
        CAST(DATEADD(DAY, 1, @EndDate2) AS DATETIME2),
        1150000.00,
        N'Hợp đồng quá hạn trên 30 ngày (35 ngày), đã chuyển defaulted — đủ điều kiện để Manager thanh lý.'
    );
    DECLARE @Case2Id BIGINT = SCOPE_IDENTITY();

    INSERT INTO [core].[delinquency_actions] ([delinquency_case_id], [action_type], [performed_by], [details], [occurred_at])
    VALUES
        (@Case2Id, 'credential_suspended', NULL, N'{"note":"Tự động khóa PIN do quá hạn thanh toán","suspendedCount":1,"system":true}', CAST(DATEADD(DAY, 1, @EndDate2) AS DATETIME2)),
        (@Case2Id, 'termination_started', NULL, N'{"note":"Agreement transitioned to defaulted after 35 days overdue.","system":true}', CAST(DATEADD(DAY, 31, @EndDate2) AS DATETIME2));

    PRINT N'>>> 8. Đồng bộ pricing_configs, storage_categories, policy_versions, fee_rules (gồm late_fee) & ca trực...';
    IF OBJECT_ID(N'[core].[pricing_configs]', N'U') IS NOT NULL
    BEGIN
        IF EXISTS (SELECT 1 FROM [core].[pricing_configs])
            UPDATE [core].[pricing_configs] SET [price_per_square_meter] = 250000.00, [updated_at] = SYSUTCDATETIME();
        ELSE
            INSERT INTO [core].[pricing_configs] ([price_per_square_meter]) VALUES (250000.00);
    END;

    IF OBJECT_ID(N'[core].[storage_categories]', N'U') IS NOT NULL
    BEGIN
        MERGE INTO [core].[storage_categories] AS target
        USING (
            VALUES
                (N'Kho hàng khô',            0.00,       1),
                (N'Kho mát điều hòa',        500000.00,  1),
                (N'Kho lạnh / Thủy hải sản', 1000000.00, 1),
                (N'Kho sưởi ấm',             800000.00,  1)
        ) AS src([name], [surcharge_amount], [is_active])
        ON target.[name] = src.[name]
        WHEN MATCHED THEN
            UPDATE SET target.[surcharge_amount] = src.[surcharge_amount], target.[is_active] = src.[is_active]
        WHEN NOT MATCHED THEN
            INSERT ([name], [surcharge_amount], [is_active]) VALUES (src.[name], src.[surcharge_amount], src.[is_active]);
    END;

    -- Đảm bảo có chính sách quá hạn hiệu lực (grace_days = 0, default_after_days = 30)
    IF NOT EXISTS (SELECT 1 FROM [core].[policy_versions] WHERE [policy_type] = N'overdue' AND [valid_to] IS NULL)
    BEGIN
        INSERT INTO [core].[policy_versions] ([policy_type], [version], [content], [valid_from], [valid_to], [created_by])
        VALUES (N'overdue', N'2026.1', N'{"grace_days":0,"late_fee_from_day":1,"suspend_access_from_day":1,"default_after_days":30}', CONVERT(date, '2026-01-01', 23), NULL, @OpsId);
    END;

    -- Đảm bảo chính sách phí phạt trễ hạn (50.000đ/ngày) & phí xử lý chuyển cơ sở (150.000đ)
    IF NOT EXISTS (SELECT 1 FROM [core].[fee_rules] WHERE [code] = N'LATE_FEE_DAILY_DEFAULT' AND [facility_id] IS NULL)
    BEGIN
        INSERT INTO [core].[fee_rules] (
            [facility_id], [code], [fee_type], [calculation_method], [amount],
            [grace_days], [conditions], [valid_from], [valid_to], [is_active], [created_by]
        )
        VALUES (
            NULL, N'LATE_FEE_DAILY_DEFAULT', N'late_fee', N'flat', 50000.00, 0,
            N'{"scope":"system_default","reason":"Phí phạt trễ hạn tiêu chuẩn 50.000đ/ngày sau hạn thanh toán"}',
            CONVERT(date, '2026-01-01', 23), NULL, 1, @OpsId
        );
    END
    ELSE
    BEGIN
        UPDATE [core].[fee_rules]
        SET [amount] = 50000.00, [grace_days] = 0, [is_active] = 1, [valid_to] = NULL
        WHERE [code] = N'LATE_FEE_DAILY_DEFAULT' AND [facility_id] IS NULL;
    END;

    IF NOT EXISTS (SELECT 1 FROM [core].[fee_rules] WHERE [code] = N'CROSS_FACILITY_PROCESSING_FEE' AND [facility_id] IS NULL)
    BEGIN
        INSERT INTO [core].[fee_rules] (
            [facility_id], [code], [fee_type], [calculation_method], [amount],
            [grace_days], [conditions], [valid_from], [valid_to], [is_active], [created_by]
        )
        VALUES (
            NULL, N'CROSS_FACILITY_PROCESSING_FEE', N'transfer_processing_fee', N'flat', 150000.00, 0,
            N'{"scope":"cross_facility","reason":"Initial default cross-facility transfer processing fee policy"}',
            CONVERT(date, '2026-01-01', 23), NULL, 1, @OpsId
        );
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

    -- Làm mới ca trực hôm nay cho cả 2 cơ sở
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

    PRINT N'>>> 9. Bật lại & xác thực toàn bộ constraints và triggers...';
    EXEC sp_msforeachtable 'ALTER TABLE ? WITH CHECK CHECK CONSTRAINT ALL';
    EXEC sp_msforeachtable 'ALTER TABLE ? ENABLE TRIGGER ALL';

    COMMIT TRANSACTION;
    PRINT N'======================================================================';
    PRINT N'>>> THIẾT LẬP DATABASE V2 (GIÁ THỰC TẾ + DATA TEST QUÁ HẠN) THÀNH CÔNG!';
    PRINT N'======================================================================';
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    DECLARE @ErrMsg NVARCHAR(4000) = ERROR_MESSAGE();
    RAISERROR(@ErrMsg, 16, 1);
END CATCH;
