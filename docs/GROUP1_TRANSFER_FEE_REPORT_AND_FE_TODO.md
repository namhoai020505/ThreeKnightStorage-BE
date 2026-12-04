# Báo Cáo Hoàn Thành: Phí Xử Lý Chuyển Cơ Sở & Phí Vệ Sinh Kho Cũ + ToDo Cho Frontend

> **Phạm vi:** Nhóm 1 — Chính sách Phí Chuyển Cơ Sở (`G1-FEE-01`), Phí Vệ Sinh Kho Cũ Theo Phương Án 3 Hybrid (`G1-FEE-02`), Đồng thuận Báo Giá & Phê Duyệt Chuyển Kho 1 Phía (Manager cơ sở nguồn / Admin)  
> **Cập nhật:** 2026-12-05  
> **Trạng thái Backend & Database:** Hoàn thành & đã xác minh test (`221/221` automated unit/pipeline tests passed; đã đồng bộ LocalDB `SelfStoragePRN222`; riêng `Phase3Group1SqlServerEndToEndTests` lỗi tìm đường dẫn `DB/` khi chạy từ thư mục `scratch\testbin`, và `Phase3Group1HttpIntegrationTests` có lỗi SSL `PartialChain` có sẵn)

---

## Phần 1: Báo Cáo Triển Khai Backend & Database

### 1.1. Tóm tắt quy tắc nghiệp vụ đã cài đặt

1. **Phí xử lý chuyển cơ sở (`CROSS_FACILITY_PROCESSING_FEE` — `transfer_processing_fee`):**
   - Áp dụng **chỉ khi chuyển khác cơ sở** (`RequestedFacilityId != Agreement.FacilityId`), tính theo loại `flat` không phụ thuộc diện tích ô kho.
   - Chuyển **cùng cơ sở**: `processingFee = 0`.
   - Phí vận chuyển (`shippingFee`): luôn `0` (`CUSTOMER_SELF_TRANSPORT` — khách hàng tự vận chuyển đồ đạc).
   - Giá trị mặc định khởi tạo: **150,000 VNĐ** (`OperationsConstants.InitialSeedCrossFacilityProcessingFee`).
   - Chỉ **`SystemAdministrator`** được cấu hình/chỉnh sửa với mọi mức tiền hợp lệ **`>= 0`** (tối đa 2 chữ số thập phân trong chuẩn `numeric(14,2)`, **không khóa trần 100,000–200,000đ** để linh hoạt theo trượt giá/lạm phát), **bắt buộc có `reason`** để ghi nhận lịch sử kiểm toán.
   - Tra cứu theo ngày rời kho (`ValidFrom <= MoveOutDate` và `ValidTo == null || ValidTo > MoveOutDate`). Nếu thiếu biểu phí hiệu lực, trả `422 Validation` (`Rental.TransferProcessingFeeNotConfigured`), **không fallback về 0**.

2. **Phí vệ sinh kho cũ (`OLD_UNIT_CLEANING_UT_{UnitTypeId}` — `cleaning_fee`, Phương án 3 Hybrid):**
   - Chốt **minh bạch 1 lần ngay từ đầu** theo hợp đồng và loại kho cũ (không thu thêm phụ phí vệ sinh ngoài hợp đồng hậu chuyển kho):
     - Đọc cờ `basic_cleaning_included` trong `PolicyVersion.Content` của hợp đồng thuê (policy mặc định `2026.1` đã gắn sẵn `"basic_cleaning_included":false`):
       - Nếu `basic_cleaning_included == true`: `cleaningFee = 0` (`cleaningFeePolicyStatus = "included_in_contract"`), **không thu trùng**.
       - Nếu `basic_cleaning_included == false`: tra `FeeRules` đang hiệu lực (`IsActive = true`, `FacilityId == null`, `FeeType = "cleaning_fee"`, `Code = "OLD_UNIT_CLEANING_UT_{FromUnit.UnitTypeId}"`) theo **loại kho cũ rời đi**, không phụ thuộc loại kho đích hay khoảng cách.
     - **Mức seed mặc định theo Phương án 3 (Hybrid theo loại kho):**
       - **Kho khô (`S-DRY`, `M-DRY`, `MINI-DRY`):** **`0 VNĐ`** (miễn phí vệ sinh cơ bản theo chuẩn *Broom-Swept*).
       - **Kho chuyên dụng:** `S-SEAFOOD` (`100,000đ`), `M-SEAFOOD` (`150,000đ` ở CleanInstall/Full; `140,000đ` đang chạy ở LocalDB), `M-WARM` (`100,000đ`), `L-WARM` (`120,000đ`), `XL-CLIMATE` (`150,000đ`).
     - Nếu hợp đồng chưa khai báo `basic_cleaning_included` trong `PolicyVersion.Content`: trả `422` (`Rental.CleaningPolicyNotConfigured`).
     - Nếu `basic_cleaning_included == false` nhưng chưa cấu hình biểu phí cho `UnitTypeId` cũ: trả `422` (`Rental.CleaningFeeNotConfigured`).

3. **Phát sinh hư hỏng / sự cố sau kiểm tra kho (Flow 7):**
   - Bỏ khái niệm phụ phí vệ sinh vượt chuẩn (`extraordinary_cleaning`) tách riêng.
   - Nếu khách làm **hư hỏng tài sản, hỏng khóa, hư hại vách/sàn** khi trả hoặc sử dụng kho, xử lý thống nhất qua **Flow 7 — Support Request and Issue Handling Flow** (`POST /api/staff/tickets/{id}/propose-charge` → Manager duyệt `PUT /api/manager/charge-proposals/{id}/decide` → tạo hóa đơn `LineType = "damage"`), hoặc qua bước nghiệm thu trả kho (`SubmitInspectionReportAsync`).

4. **Snapshot không hồi tố & Khóa sửa biểu phí đang sử dụng:**
   - Khi tạo yêu cầu chuyển kho (`UnitTransferRequest`), toàn bộ dòng phí được lưu snapshot vào `[core].[unit_transfer_requests]` gồm: `processing_fee`, `processing_fee_rule_id`, `cleaning_fee`, `cleaning_fee_rule_id`, `applied_policy_version_id`, `fee_snapshot_json`.
   - Khi Admin cập nhật biểu phí đã từng áp dụng cho transfer hoặc đã qua ngày hiệu lực (`ValidFrom < today`), hệ thống chặn sửa đè các trường cốt lõi (`409 Operations.FeeRuleInUse`) để tránh ảnh hưởng giao dịch/hợp đồng cũ — Admin cần đặt `ValidTo` chốt kỳ cũ và tạo rule mới với `ValidFrom` mới.
   - Mọi thao tác tạo/cập nhật biểu phí đều ghi vào `[core].[audit_logs]` (`EntityType = "FeeRule"`, kèm `OldValues`, `NewValues`, `Reason`, `ActorUserId`).

5. **Luồng đồng thuận khách hàng, phê duyệt 1 phía & thanh toán:**
   - **Bước 1 (Preview):** Khách gọi preview thấy tách dòng `feeLines` (`DIFF_RENT`, `DIFF_DEPOSIT`, `CROSS_FACILITY_PROCESSING_FEE`, `OLD_UNIT_CLEANING_UT_{id}`, `CUSTOMER_SELF_TRANSPORT`).
   - **Bước 2 (Tạo yêu cầu & Chấp thuận phí):** Khách tạo yêu cầu (`acceptFeeQuote: true` hoặc `false`). Nếu chưa chấp thuận (`customerAcceptedAt == null`), khách phải gọi `POST .../accept-fees` trước.
   - **Bước 3 (Phê duyệt 1 phía):** Chỉ **Manager cơ sở nguồn** (`FromUnit.FacilityId`) hoặc **`SystemAdministrator`** có quyền duyệt/từ chối (`PUT /api/manager/transfer-requests/{id}/decide`). Manager chỉ thuộc cơ sở đích hoặc cơ sở khác bị chặn `403` (`Manager.NotAssignedToFacility`). Nếu `totalPaidAmount > 0` mà `customerAcceptedAt == null`, trả `409` (`Manager.TransferNotAcceptedByCustomer`). Khi duyệt, BE giữ chỗ ô kho đích (`Reserved`) và tạo hóa đơn tách dòng `InvoiceLines` (`Rent`, `Deposit`, `Fee`, `Service`).
   - **Bước 4 (Thanh toán & Thực thi):** Webhook PayOS/SePay kiểm tra điều kiện yêu cầu phải có `ReviewedAt` (đã duyệt); nếu tiền về trước khi duyệt sẽ bị cách ly xử lý hoàn/đối soát, không tự chuyển kho (`ExecutePaidUnitTransferAsync` yêu cầu `transfer.ReviewedAt.HasValue`).

---

### 1.2. Database & Scripts đã cập nhật

- [Migration_Add_TransferFeeStructureAndSnapshots.sql](file:///c:/Users/namho/Downloads/FPT/swp/SelfStorageSystem-BE/DB/Migration_Add_TransferFeeStructureAndSnapshots.sql): Bổ sung `SET ANSI_NULLS ON; SET QUOTED_IDENTIFIER ON;`, constraint `CK_fee_rules_fee_type`, seed rule mặc định `CROSS_FACILITY_PROCESSING_FEE` (`150,000đ`), **8 rule `OLD_UNIT_CLEANING_UT_1..8` theo Phương án 3 Hybrid**, cập nhật policy `rental_terms` `2026.1` với `"basic_cleaning_included":false`, và thêm các cột snapshot + FK + filtered index cho `[core].[unit_transfer_requests]`.
- [SelfStoragePRN222_SQLServer_CleanInstall.sql](file:///c:/Users/namho/Downloads/FPT/swp/SelfStorageSystem-BE/DB/SelfStoragePRN222_SQLServer_CleanInstall.sql): Cài mới 58 bảng core cùng `rental_terms` `2026.1` (`basic_cleaning_included: false`) và bộ rule Hybrid `OLD_UNIT_CLEANING_UT_1..8`.
- [SelfStoragePRN222_SQLServer_Full.sql](file:///c:/Users/namho/Downloads/FPT/swp/SelfStorageSystem-BE/DB/SelfStoragePRN222_SQLServer_Full.sql): Script gộp đầy đủ **60 bảng core**, `rental_terms` `2026.1` (`basic_cleaning_included: false`), `CROSS_FACILITY_PROCESSING_FEE` (`150,000đ`), **8 rule `OLD_UNIT_CLEANING_UT_1..8`**, cùng **6 tài khoản test** (mật khẩu chung: `1`):
  - `admin@gmail.com` (`system_administrator`)
  - `staff@gmail.com` (`facility_staff` — HCM, `facilityId = 1`)
  - `staff1@gmail.com` (`facility_staff` — Hà Nội, `facilityId = 2`)
  - `manager@gmail.com` (`facility_manager` — HCM, `facilityId = 1`)
  - `manager1@gmail.com` (`facility_manager` — Hà Nội, `facilityId = 2`)
  - `customer@gmail.com` (`storage_customer`)
- [DbSeeder.cs](file:///c:/Users/namho/Downloads/FPT/swp/SelfStorageSystem-BE/BE/SelfStorageSystem.Infrastructure/Persistence/DbSeeder.cs): Cập nhật `2026.1-SEED` với `"basic_cleaning_included":false` và seed idempotent `EnsureFeeRuleAsync` cho cả `OLD_UNIT_CLEANING_UT_*` (`0đ` cho kho khô, `120,000đ` cho kho climate).
- **LocalDB `SelfStoragePRN222`:** Đã chạy migration & đồng bộ đủ `OLD_UNIT_CLEANING_UT_1..8` (kho khô `UT_1`, `UT_2`, `UT_6` = `0.00đ`, kho chuyên dụng `UT_3, 4, 5, 7, 8` = `100k–150k`) và `policy_versions id=1` (`basic_cleaning_included: false`).

> **Lưu ý kỹ thuật khi cấu hình Cleaning Fee:** Trong `ResolveTransferFeeBreakdownAsync` ([CustomerRentalService.cs](file:///c:/Users/namho/Downloads/FPT/swp/SelfStorageSystem-BE/BE/SelfStorageSystem.Infrastructure/Services/CustomerRentalService.cs#L2356-L2366)), Backend đang tra quy tắc phí vệ sinh kho cũ với điều kiện `r.FacilityId == null` (áp dụng toàn hệ thống theo `UnitTypeId`). Do đó khi gọi `PUT /api/admin/pricing/cleaning-fees`, **nên truyền `facilityId: null`** để rule được áp dụng cho giao dịch chuyển kho của khách hàng.

---

### 1.3. API Contract mới & cập nhật

#### A. Admin Pricing APIs (`SystemAdministrator` only — [AdminController.cs](file:///c:/Users/namho/Downloads/FPT/swp/SelfStorageSystem-BE/BE/SelfStorageSystem/Controllers/AdminController.cs#L340-L388))

| Method & Route | Mục đích | Request / Query chính | Response chính |
|---|---|---|---|
| `GET /api/admin/pricing/transfer-fees` | Lấy danh sách phí xử lý chuyển cơ sở, phí vệ sinh kho cũ theo `UnitType`, và 50 log thay đổi gần nhất | Query: `effectiveOn?` (`DateOnly`) | `AdminTransferFeeOverviewDto` (`processingFees`, `cleaningFees`, `auditHistory`) |
| `PUT /api/admin/pricing/transfer-processing-fee` | Tạo mới / cập nhật phí xử lý chuyển cơ sở (`>= 0`, không khóa trần) | `{ id?, amount, validFrom, validTo?, reason, isActive }` (`AdminUpsertTransferProcessingFeeRequest`) | `OperationsFeeDto` |
| `PUT /api/admin/pricing/cleaning-fees` | Tạo mới / cập nhật phí vệ sinh kho cũ theo `UnitTypeId` | `{ id?, facilityId?, unitTypeId, amount, validFrom, validTo?, reason, isActive }` (`AdminUpsertOldUnitCleaningFeeRequest`) | `OperationsFeeDto` |

#### B. Customer Transfer APIs ([CustomerRentalsController.cs](file:///c:/Users/namho/Downloads/FPT/swp/SelfStorageSystem-BE/BE/SelfStorageSystem/Controllers/CustomerRentalsController.cs#L342-L460) & [RentalsV1Controller.cs](file:///c:/Users/namho/Downloads/FPT/swp/SelfStorageSystem-BE/BE/SelfStorageSystem/Controllers/RentalsV1Controller.cs#L287-L373))

- **Preview chuyển kho:**
  - `GET /api/v1/rentals/{agreementId}/transfer/preview` (hoặc `/api/customer/rentals/{agreementId}/transfer-preview`)
  - Query: `requestedFacilityId?`, `requestedUnitTypeId?`, `moveOutDate?` (có alias hỗ trợ `targetFacilityId`, `targetUnitTypeId`, `targetMoveDate`).
  - Response `TransferPreviewDto` bổ sung: `processingFee`, `cleaningFee`, `shippingFee`, `appliedPolicyVersionId`, `cleaningFeePolicyStatus` (`"included_in_contract"` | `"separate_unit_type_fee"` | `"no_active_unit"`), `feeLines[]` (`{ code, label, feeCategory, amount, feeRuleId, policyVersionId, unitTypeId, notes }`), `transferType`.
- **Tạo yêu cầu chuyển kho:**
  - `POST /api/v1/rentals/{agreementId}/transfer` (hoặc `/api/customer/rentals/{agreementId}/transfer-request`)
  - Request `CreateTransferRequest`: `{ requestedUnitTypeId, requestedFacilityId, moveOutDate, moveInDate, reason, supportTicketId?, acceptFeeQuote }`
  - Response `UnitTransferRequestDto` bổ sung: `processingFee`, `shippingFee`, `appliedPolicyVersionId`, `customerAcceptedAt`, `supportTicketId`, `supportTicketNo`, `feeLines[]`.
- **Chấp thuận báo giá phí:**
  - `POST /api/v1/rentals/transfers/{transferId}/accept-fees` (hoặc `/api/customer/rentals/transfer-requests/{transferRequestId}/accept-fees`)
  - Request `AcceptTransferFeesRequest?`: `{ accepted: true }`
  - Response: `UnitTransferRequestDto` với `customerAcceptedAt` đã được gán timestamp.

#### C. Manager & Staff APIs

- `GET /api/manager/facilities/{facilityId}/transfer-requests` -> `ManagerTransferRequestDto[]` (có `processingFee`, `cleaningFee`, `shippingFee`, `appliedPolicyVersionId`, `customerAcceptedAt`, `supportTicketId`, `supportTicketNo`, `transferType`).
- `PUT /api/manager/transfer-requests/{id}/decide` -> `ManagerDecideTransferRequest` (`{ decision: "approved" | "rejected", targetUnitId?, reviewNotes? }`). Yêu cầu quyền **Manager cơ sở nguồn** hoặc `SystemAdministrator`.
- `POST /api/staff/tickets/{id}/propose-charge` (hoặc `/api/staff/support-tickets/{id}/propose-charge`) -> Flow 7 đề xuất bồi thường hư hỏng/sự cố; Manager duyệt qua `PUT /api/manager/charge-proposals/{id}/decide` tạo hóa đơn `LineType = "damage"`.

---

### 1.4. Kết quả kiểm thử đã xác minh

Chạy lại toàn bộ sau các chỉnh sửa Phương án 3 trên `SelfStorageSystem.Tests` (build vào thư mục tạm `scratch\testbin`, ngày `2026-12-05`):

- **Tổng kết:** **221/221 Passed** (`0 Failed`, `0 Skipped`), bao gồm:
  - `TransferFeesAndCleaningTests` (10 tests): mặc định 150k, cho phép mọi mức `>= 0` kể cả `> 200k` (`250k`/`350k`) để phù hợp trượt giá, chặn giá trị âm (`422`), bắt buộc `Reason` & audit log, chỉ thu khi khác cơ sở, `shippingFee = 0`, hiệu lực theo ngày & snapshot không hồi tố, tra theo loại kho cũ, Phương án 3 Hybrid (kho khô `0đ`, kho chuyên dụng thu theo `UnitTypeId`), miễn phí khi hợp đồng bao gồm vệ sinh cơ bản, strict 422 khi thiếu policy/rule, đề xuất đền bù hư hỏng theo Flow 7 (`LineType = damage`), chặn thu phí trước khi khách chấp thuận & Manager duyệt, phân quyền `SystemAdministrator` trên HTTP pipeline.
  - `UnitTransferGroup1Tests` (10 tests): pending chờ duyệt, tạo support ticket khi khác cơ sở, validation reason/ticket, `422` khi thiếu rate cơ sở đích, SePay/PayOS webhook chặn thực thi trước khi duyệt & cách ly tiền nếu bị từ chối, phân quyền Manager nguồn vs Manager đích (`403`), thiết kế EF Core FK/Index cho `SupportTicketId`.
  - Cùng các bộ: `BusinessOperationsServiceTests`, `Phase2DomainAndSchemaTests`, `CustomerRentalServiceTests`, `FacilityManagerServiceTests`, `FacilityStaffServiceTests`, `OperationsAuthorizationTests`, `OperationsConsumerCompatibilityTests`, `TransferWebhookRegressionTests`, `ManagerRound2Tests`.

> **Các giới hạn test còn tồn tại:**
> - `Phase3Group1SqlServerEndToEndTests` khi chạy từ `scratch\testbin` báo thiếu đường dẫn `DB/SelfStoragePRN222_SQLServer_CleanInstall.sql` do `AppContext.BaseDirectory` không ở `BE\SelfStorageSystem.Tests\bin\Debug\net8.0`; chưa chạy lại trực tiếp từ `bin` chuẩn do `SelfStorageSystem.exe` đang chạy lock DLL.
> - `Phase3Group1HttpIntegrationTests` trước đó từng có 1 lỗi môi trường chứng chỉ SSL `PartialChain` có sẵn.
> - Hiện tượng phụ đã kiểm tra khi đánh giá Notification: [FacilityManagerService.UnitsAndMap.cs](file:///c:/Users/namho/Downloads/FPT/swp/SelfStorageSystem-BE/BE/SelfStorageSystem.Infrastructure/Services/FacilityManagerService.UnitsAndMap.cs) và [TransferExpiryWorker.cs](file:///c:/Users/namho/Downloads/FPT/swp/SelfStorageSystem-BE/BE/SelfStorageSystem.Infrastructure/BackgroundJobs/TransferExpiryWorker.cs) chưa gọi `IRealtimeNotifier.SendTransferRequestUpdateAsync` hay ghi `[core].[notifications]` khi duyệt/từ chối/hết hạn chuyển kho, và BE chưa có `NotificationsController` REST API.

---

## Phần 2: Danh Sách ToDo Cho Frontend (`SelfstorageSystem-FE`)

> Đối chiếu trực tiếp trên code hiện tại của repo `SelfstorageSystem-FE` ngày `2026-12-05`.

### ToDo 1 (Admin): Trang `/admin-pricing` — Quản lý Phí Chuyển Cơ Sở, Phí Vệ Sinh Kho Cũ & Audit Log
- **Hiện trạng FE:** [AppRoutes.jsx](file:///c:/Users/namho/Downloads/FPT/swp/SelfstorageSystem-FE/FE/src/routes/AppRoutes.jsx#L166) đang trỏ `/admin-pricing` tới [ManagerPricing.jsx](file:///c:/Users/namho/Downloads/FPT/swp/SelfstorageSystem-FE/FE/src/pages/ManagerPricing.jsx). Trang này hiện mới gọi `GET /manager/pricing/fees` và `PUT /manager/pricing/fees` với form chung chung (`code`, `feeType`, `calculationMethod`), chưa hỗ trợ `unitTypeId`, `reason` hay bảng `auditHistory`.
- **Công việc cần làm:**
  - [ ] Thêm API methods (trong `managerCoreService.js` hoặc tạo `adminPricingService.js`):
    - `getTransferFeeOverview(effectiveOn?)` -> `GET /api/admin/pricing/transfer-fees`
    - `upsertTransferProcessingFee(payload)` -> `PUT /api/admin/pricing/transfer-processing-fee`
    - `upsertOldUnitCleaningFee(payload)` -> `PUT /api/admin/pricing/cleaning-fees`
  - [ ] Thêm Tab/Section **"Biểu phí chuyển kho"** trên giao diện Admin (`/admin-pricing`, chỉ render với `ADMIN_ROLES`):
    - Form cấu hình **Phí xử lý chuyển cơ sở**: nhập `amount` (`>= 0`, **không khóa trần 200,000đ**), `validFrom`, `validTo` (**không bắt buộc**, cho phép để trống), `isActive`, và ô **`reason` bắt buộc**.
    - Bảng & Form cấu hình **Phí vệ sinh kho cũ theo Loại kho (`UnitType`)**: dropdown chọn `unitTypeId`, nhập `amount`, `validFrom`, `validTo?`, `reason` bắt buộc; **truyền `facilityId: null`** để đồng bộ với rule global khi Backend tra cứu phí.
    - Xử lý thông báo rõ khi BE trả lỗi `409 Operations.FeeRuleInUse`: hướng dẫn Admin **tạo phiên bản rule mới với `validFrom` mới** thay vì sửa trực tiếp rule đang hiệu lực/đã được gán vào giao dịch.
  - [ ] Hiển thị bảng **Lịch sử thay đổi biểu phí (`auditHistory`)**: `occurredAt`, `actorEmail`, `action`, `reason`, `oldValues`, `newValues`.

---

### ToDo 2 (Customer): Luồng Xem Báo Giá Tách Dòng & Chấp Thuận Phí Chuyển Kho
- **Hiện trạng FE:**
  - [rentalApi.js](file:///c:/Users/namho/Downloads/FPT/swp/SelfstorageSystem-FE/FE/src/services/api/rentalApi.js#L101-L132) và [customerRentalService.js](file:///c:/Users/namho/Downloads/FPT/swp/SelfstorageSystem-FE/FE/src/api/customerRentalService.js#L4-L22) **chưa có** hàm gọi `POST /api/v1/rentals/transfers/{transferId}/accept-fees`.
  - [UnitTransferRequest.jsx](file:///c:/Users/namho/Downloads/FPT/swp/SelfstorageSystem-FE/FE/src/components/UnitTransferRequest.jsx#L918-L943) mới hiển thị `diffRentAmount`, `diffDepositAmount`, `cleaningFee`; **chưa hiển thị** `processingFee`, `shippingFee` (`0đ`), `feeLines[]`, `cleaningFeePolicyStatus`, và chưa có bước chấp thuận phí (`acceptFeeQuote` / nút xác nhận phí) hay trạng thái chờ Manager duyệt trước khi thanh toán.
- **Công việc cần làm:**
  - [ ] Thêm `acceptTransferFees(transferId, accepted = true)` vào `rentalApi.js` và export qua `customerRentalService.js` (`POST /v1/rentals/transfers/${transferId}/accept-fees`).
  - [ ] Trong phần **Preview (`transfer/preview`)** của `UnitTransferRequest.jsx`:
    - Render đầy đủ bảng tách dòng từ `preview.feeLines` (fallback sang từng field `diffRentAmount`, `diffDepositAmount`, `processingFee`, `cleaningFee`, `shippingFee`):
      - Ghi chú rõ **Phí vận chuyển: 0 đ (Khách tự vận chuyển)**.
      - Nếu `cleaningFeePolicyStatus === "included_in_contract"`, hiển thị badge **"Đã bao gồm vệ sinh cơ bản trong hợp đồng (0 đ)"**.
    - Hiển thị thông báo lỗi dễ hiểu nếu BE trả `422`: `Rental.TransferProcessingFeeNotConfigured`, `Rental.CleaningPolicyNotConfigured`, `Rental.CleaningFeeNotConfigured`, `Rental.TargetFacilityRateNotFound`.
    - Thêm checkbox **`"Tôi đã xem chi tiết các khoản phí chuyển kho và đồng ý áp dụng báo giá này"`** (`acceptFeeQuote`) khi submit, hoặc cho phép gửi dạng nháp (`acceptFeeQuote: false`) rồi bấm nút **"Chấp thuận báo giá"** gọi `acceptTransferFees` sau đó.
  - [ ] Trong phần **Trạng thái yêu cầu đã tạo (`result`)** của `UnitTransferRequest.jsx`:
    - Tách rõ các trạng thái UI theo đúng state machine của BE:
      1. `status === "pending"` và `totalPaidAmount > 0 && !customerAcceptedAt`: hiện card **Cần khách hàng chấp thuận mức phí** + nút gọi `accept-fees`.
      2. `status === "pending"` và đã `customerAcceptedAt != null`: hiện thông báo **"Đã đồng ý mức phí — Đang chờ Quản lý cơ sở nguồn phê duyệt & gán ô kho mới"** (chưa hiển thị nút thanh toán VietQR/PayOS lúc này).
      3. `status === "pending_payment"` (có `invoiceId` và `holdUntil`): lúc này mới hiển thị QR / nút **Thanh toán qua PayOS** + đếm ngược `holdUntil`.
    - Hiển thị đầy đủ tách dòng `result.feeLines` hoặc `processingFee` + `cleaningFee` + `shippingFee = 0` trong khối tóm tắt chi phí.

---

### ToDo 3 (Manager): Màn Hình Duyệt Yêu Cầu Chuyển Kho (`/manager-transfer-requests`)
- **Hiện trạng FE:** [ManagerTransferRequests.jsx](file:///c:/Users/namho/Downloads/FPT/swp/SelfstorageSystem-FE/FE/src/pages/ManagerTransferRequests.jsx#L438-L520) chưa hiển thị `processingFee`, `cleaningFee`, `customerAcceptedAt`, `supportTicketNo`, chưa có nút **Từ chối (Reject)** trên UI (dòng 508–519 mới có nút Approve), và chưa phân biệt Manager cơ sở nguồn vs cơ sở đích.
- **Công việc cần làm:**
  - [ ] Bổ sung hiển thị chi tiết tài chính trên card `request`: `diffRentAmount`, `diffDepositAmount`, `processingFee`, `cleaningFee`, `totalPaidAmount`, `transferType`, và `supportTicketNo` (nếu chuyển khác cơ sở).
  - [ ] Hiển thị trạng thái đồng thuận phí của khách: badge **"Khách đã đồng ý phí"** (`customerAcceptedAt != null`) hoặc **"Chờ khách đồng ý phí"** (`totalPaidAmount > 0 && !customerAcceptedAt`). Khóa hoặc cảnh báo ở nút **Chấp thuận** nếu khách chưa chấp thuận (tránh lỗi `409 Manager.TransferNotAcceptedByCustomer`).
  - [ ] Bổ sung nút **Từ chối (`rejected`)** bên cạnh nút **Chấp thuận (`approved`)** kèm validate nhập `reviewNotes`.
  - [ ] Phân biệt quyền **Manager cơ sở nguồn** vs **Manager cơ sở đích** trên giao diện chuyển khác cơ sở:
    - Lưu ý DTO hiện tại (`ManagerTransferRequestDto`) trả `fromUnitId`, `fromUnitCode` và `requestedFacilityId` (chưa trả `fromFacilityId`). Do đó hoặc BE bổ sung `fromFacilityId`, hoặc FE đối chiếu `fromUnitId` với danh sách unit của cơ sở hiện tại (`facilityId`): nếu yêu cầu chuyển đến cơ sở này (`requestedFacilityId === facilityId` nhưng `fromUnitId` thuộc cơ sở khác) và user không phải `SystemAdministrator`, ẩn/disable nút duyệt với nhãn **"Chuyển đến cơ sở này — Chờ Manager cơ sở nguồn phê duyệt"** (tránh bấm bị `403 Manager.NotAssignedToFacility`).

---

### ToDo 4 (Staff & Manager — Flow 7): Đề Xuất Chi Phí Hư Hỏng / Sự Cố
- **Hiện trạng FE:** [StaffTicketCharge.jsx](file:///c:/Users/namho/Downloads/FPT/swp/SelfstorageSystem-FE/FE/src/pages/StaffTicketCharge.jsx) và [staffSupportService.js](file:///c:/Users/namho/Downloads/FPT/swp/SelfstorageSystem-FE/FE/src/api/staffSupportService.js) đang phục vụ đề xuất thu phí sự cố/hư hỏng trong Flow 7. Vì không còn nhánh phụ phí vệ sinh vượt chuẩn, FE không cần luồng chọn/bắt lỗi riêng cho vệ sinh vượt chuẩn.
- **Công việc cần làm:**
  - [ ] Giữ nguyên luồng đề xuất chi phí hư hỏng/sự cố của Flow 7 (`damage`, `lost_key_fee`, `maintenance_fee`), hiển thị ảnh minh chứng đính kèm (nếu Staff có upload) để Manager dễ đối chiếu khi duyệt.

---

## Phần 3: Lộ Trình Workflow Đề Xuất Cho Các Bước Tiếp Theo

Để tuân thủ chặt chẽ [AGENTS.md](file:///c:/Users/namho/Downloads/FPT/swp/SelfStorageSystem-BE/AGENTS.md) và giảm tối đa bug phải sửa/test lặp nhiều lần từ các nhóm sau:
1. Trước mỗi nhóm nghiệp vụ mới, luôn load & chạy tuần tự các skill tương ứng trong `.agents/skills/`:
   - `business-scenario-architect` -> chốt rule/edge-cases & state transitions trước khi code.
   - `data-analysis-db-architect` -> kiểm tra schema/index/trigger trước khi sửa DB.
   - `clean-architecture-engineer` + `smart-concise-coder` -> triển khai đúng tầng và đồng bộ SQL scripts.
   - `bmad-tea-test-design` / `bmad-tea-automate` / `bmad-tea-trace` -> thiết kế test matrix & tự động hóa trước khi bàn giao.
2. Trước khi triển khai Nhóm 2–7: nên dựng **Notification Core tối thiểu** (`GET /api/notifications`, `mark-read`, helper lưu DB + push SignalR dùng chung) và nối luôn sự kiện Transfer duyệt/từ chối/hết hạn để các nhóm sau dùng thống nhất một chuẩn.
