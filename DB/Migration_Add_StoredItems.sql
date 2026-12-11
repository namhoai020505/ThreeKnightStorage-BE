/* ============================================================================
   ThreeKnightStorage - Database Migration Script
   Mục đích:
     - Dành cho các thành viên trong nhóm ĐÃ CÓ SẴN DATABASE từ trước
       và muốn giữ nguyên dữ liệu test hiện tại.
     - Tự động kiểm tra và tạo mới bảng [core].stored_items nếu chưa có.
     - Tự động bổ sung cột [location_note] nếu bảng đã tồn tại nhưng thiếu cột.

   Cách dùng:
     - Mở file này trong SSMS (hoặc công cụ Database Tool bất kỳ).
     - Nhấn Execute (F5) để chạy. Hoàn toàn an toàn, không làm mất dữ liệu cũ.
============================================================================ */

USE [ThreeKnightStorage];
GO

-- 1. Nếu máy chưa có bảng stored_items -> Tự động tạo mới
IF OBJECT_ID(N'[core].[stored_items]', N'U') IS NULL
BEGIN
    CREATE TABLE [core].stored_items (
        id bigint IDENTITY(1,1) PRIMARY KEY,
        agreement_id bigint NOT NULL REFERENCES [core].rental_agreements(id) ON DELETE CASCADE,
        item_name nvarchar(255) NOT NULL,
        category nvarchar(100),
        description nvarchar(max),
        quantity int NOT NULL DEFAULT 1 CHECK (quantity > 0),
        estimated_value numeric(14, 2) CHECK (estimated_value IS NULL OR estimated_value >= 0),
        risk_classification nvarchar(50) NOT NULL DEFAULT 'standard',
        photo_url nvarchar(500),
        location_note nvarchar(255),
        declaration_source nvarchar(50) NOT NULL DEFAULT 'customer_declared',
        verification_status nvarchar(50) NOT NULL DEFAULT 'unverified' CHECK (verification_status IN ('unverified', 'verified')),
        verified_by bigint NULL REFERENCES [core].users(id) ON DELETE NO ACTION,
        verified_at datetimeoffset(7) NULL,
        verification_note nvarchar(500) NULL,
        verified_inspection_id bigint NULL REFERENCES [core].inspections(id) ON DELETE NO ACTION,
        declared_at datetimeoffset(7) NOT NULL DEFAULT SYSUTCDATETIME(),
        updated_at datetimeoffset(7) NOT NULL DEFAULT SYSUTCDATETIME()
    );

    CREATE INDEX stored_items_agreement_id_idx 
        ON [core].stored_items (agreement_id, category);
    CREATE INDEX stored_items_agreement_verification_idx
        ON [core].stored_items (agreement_id, verification_status);

    PRINT N'Đã tạo mới bảng [core].stored_items thành công!';
END
ELSE
BEGIN
    -- 2. Nếu máy đã có bảng stored_items nhưng thiếu các cột mới -> Tự động bổ sung an toàn
    IF COL_LENGTH(N'[core].[stored_items]', N'location_note') IS NULL
        ALTER TABLE [core].stored_items ADD location_note nvarchar(255) NULL;

    IF COL_LENGTH(N'[core].[stored_items]', N'declaration_source') IS NULL
        ALTER TABLE [core].stored_items ADD declaration_source nvarchar(50) NOT NULL DEFAULT 'customer_declared';

    IF COL_LENGTH(N'[core].[stored_items]', N'verification_status') IS NULL
        ALTER TABLE [core].stored_items ADD verification_status nvarchar(50) NOT NULL DEFAULT 'unverified';

    IF NOT EXISTS (
        SELECT 1 FROM sys.check_constraints
        WHERE parent_object_id = OBJECT_ID(N'[core].[stored_items]')
          AND name = N'CK_stored_items_verification_status'
    )
        ALTER TABLE [core].stored_items
            ADD CONSTRAINT CK_stored_items_verification_status
            CHECK (verification_status IN ('unverified', 'verified'));

    IF COL_LENGTH(N'[core].[stored_items]', N'verified_by') IS NULL
        ALTER TABLE [core].stored_items ADD verified_by bigint NULL REFERENCES [core].users(id) ON DELETE NO ACTION;

    IF COL_LENGTH(N'[core].[stored_items]', N'verified_at') IS NULL
        ALTER TABLE [core].stored_items ADD verified_at datetimeoffset(7) NULL;

    IF COL_LENGTH(N'[core].[stored_items]', N'verification_note') IS NULL
        ALTER TABLE [core].stored_items ADD verification_note nvarchar(500) NULL;

    IF COL_LENGTH(N'[core].[stored_items]', N'verified_inspection_id') IS NULL
        ALTER TABLE [core].stored_items ADD verified_inspection_id bigint NULL REFERENCES [core].inspections(id) ON DELETE NO ACTION;

    IF NOT EXISTS (
        SELECT 1 FROM sys.indexes
        WHERE object_id = OBJECT_ID(N'[core].[stored_items]')
          AND name = N'stored_items_agreement_verification_idx'
    )
        CREATE INDEX stored_items_agreement_verification_idx
            ON [core].stored_items (agreement_id, verification_status);

    PRINT N'Đã kiểm tra và đồng bộ đầy đủ cột cho [core].stored_items!';
END
GO
