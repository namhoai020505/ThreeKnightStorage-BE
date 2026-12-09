# Báo Cáo Backend & ToDo Cho Frontend: Tách Vai Trò Business Operations Manager & RBAC 5 Role

> **Nhánh BE:** `feat/be-business-operations-manager-rbac`  
> **Cập nhật:** 2026-12-05  
> **Trạng thái Backend & Database:** Hoàn thành đủ 27/27 yêu cầu cho cả 5 vai trò theo chuẩn `SWP391_Fall26` (`356/356` tests passed; đã áp dụng `Migration_Restore_BusinessOperationsManager_Role.sql` lên LocalDB `SelfStoragePRN222`).

---

## Phần 1: Tóm Tắt Thay Đổi Backend & Database (Breaking RBAC Changes)

### 1.1. Phục hồi đầy đủ 5 vai trò chuẩn (`core.roles`)

| ID | `code` (DB / JWT) | API Role Name (JWT) | Tài khoản demo (LocalDB / `Setup_Deploy_Seed`) | Tài khoản `DbSeeder` | Phạm vi trách nhiệm |
| :-: | :--- | :--- | :--- | :--- | :--- |
| 1 | `storage_customer` | `Customer` | `customer@gmail.com` / `1` | `customer.one@selfstorage.local` | Thuê kho, thanh toán, quản lý kho đang thuê, ticket |
| 2 | `facility_staff` | `Staff` | `staff@gmail.com` / `1` | `staff.hcm@selfstorage.local` | Check-in, bàn giao, đổi trạng thái ô, nghiệm thu trả kho, xử lý ticket |
| 3 | `facility_manager` | `Manager` | `manager@gmail.com` / `1` | `manager.hcm@selfstorage.local` | Vận hành điểm kho được gán, **duyệt chuyển kho**, chỉnh `FacilityRate` cơ sở mình trong khung `PriceRange`, báo cáo cơ sở |
| 4 | `system_administrator` | `Admin` | `admin@gmail.com` / `1` | `admin@selfstorage.local` | **CHỈ** quản lý User, gán 5 Role, Data Access Scope (`staff-assignments`), Audit Logs, Login Histories |
| 5 | `business_operations_manager` | `BusinessOperationsManager` | **`operations@gmail.com` / `1`** | **`operations@selfstorage.local`** (`Demo@123456`) | **Toàn hệ thống:** Facilities CRUD, Rental Policies (`PolicyVersion`), Price Ranges (`PriceRange`), Rates, Extra/Overdue/Transfer/Cleaning Fees, Promotions/Fee-waiver, System Dashboard & Reports (+ CSV Export) |

### 1.2. Ma trận API Contract mới & thay đổi phân quyền

#### A. Nhóm API mới của `Business Operations Manager` (`/api/operations/*` & `/api/v1/operations/*`)

| Method | Path | Quyền truy cập | Mô tả |
| :--- | :--- | :--- | :--- |
| `GET` | `/v1/operations/dashboard/overview` | `OperationsOnly` | KPI tổng doanh thu & tỷ lệ lấp đầy chuỗi kho |
| `GET` | `/v1/operations/facilities` | `OperationsOnly` | Danh sách cơ sở toàn hệ thống (phân trang, lọc) |
| `GET` | `/v1/operations/facilities/{id}` | `OperationsOnly` | Chi tiết cơ sở |
| `POST` | `/v1/operations/facilities` | `OperationsOnly` | Tạo cơ sở mới |
| `PUT` | `/v1/operations/facilities/{id}` | `OperationsOnly` | Cập nhật thông tin cơ sở |
| `PUT` | `/v1/operations/facilities/{id}/status` | `OperationsOnly` | Đổi trạng thái cơ sở (`active`/`inactive`/`maintenance`) |
| `GET` | `/v1/operations/policies` | `OperationsOrFacilityManager` | Xem danh sách chính sách chung (`policyType`, `effectiveOn`) |
| `POST` | `/v1/operations/policies` | `OperationsOnly` | Ban hành phiên bản chính sách mới (`rental_terms`, `deposit`, `renewal`, `cancellation`, `unit_return`, `overdue`, `fee_waiver`, `transfer`; `content` là JSON object) |
| `GET` | `/v1/operations/policies/transfer-limits` | `OperationsOrFacilityManager` | Xem giới hạn chuyển kho hiệu lực (`effectiveOn`), lịch sử phiên bản & audit log *(fallback `RentalSettings` nếu chưa có `policy_versions` loại `transfer`)* |
| `PUT` | `/v1/operations/policies/transfer-limits` | `OperationsOnly` | Chỉnh trực tiếp số lần chuyển kho tối đa (`maxTransfersPerAgreement`), số lần đổi lịch (`maxTransferReschedules`), số ngày trung chuyển (`maxTransferTransitDays`), giờ cutoff (`transferRescheduleCutoffHours`) — áp dụng ngay không cần restart server |
| `GET` | `/v1/operations/price-ranges` | `OperationsOrFacilityManager` | Xem khung giá sàn–trần theo `unitTypeId` & `effectiveOn` |
| `PUT` | `/v1/operations/price-ranges` | `OperationsOnly` | Tạo/cập nhật khung giá sàn–trần (`minMonthlyRate <= maxMonthlyRate`) |
| `GET` | `/v1/operations/pricing/rates` | `OperationsOrFacilityManager` | Xem biểu giá thuê (Manager bị giới hạn theo cơ sở được gán) |
| `PUT` | `/v1/operations/pricing/rates` | `OperationsOrFacilityManager` | Cập nhật biểu giá thuê (bắt buộc nằm trong `PriceRange`, Manager chỉ sửa được cơ sở mình được gán; vượt khung trả `422`, sai cơ sở trả `403`) |
| `POST` | `/v1/operations/pricing/rates/bulk-sync` | `OperationsOrFacilityManager` | Đồng bộ biểu giá hàng loạt theo cơ sở |
| `GET` | `/v1/operations/pricing/fees` | `OperationsOrFacilityManager` | Xem danh sách biểu phí hệ thống |
| `PUT` | `/v1/operations/pricing/fees` | `OperationsOnly` | Tạo/cập nhật quy tắc phí (phạt quá hạn, hư hỏng, mất chìa, bảo trì...) |
| `GET` | `/v1/operations/pricing/transfer-fees` | `OperationsOnly` | Tổng quan phí chuyển cơ sở + phí vệ sinh kho cũ + lịch sử audit |
| `PUT` | `/v1/operations/pricing/transfer-processing-fee` | `OperationsOnly` | Cập nhật phí xử lý chuyển cơ sở (`>= 0`, bắt buộc `reason`) |
| `PUT` | `/v1/operations/pricing/cleaning-fees` | `OperationsOnly` | Cập nhật phí vệ sinh kho cũ theo `unitTypeId` |
| `GET` | `/v1/operations/promotions` | `OperationsOrFacilityManager` | Xem danh sách khuyến mãi / voucher |
| `POST` | `/v1/operations/promotions` | `OperationsOnly` | Tạo chương trình khuyến mãi / miễn giảm |
| `PUT` | `/v1/operations/promotions/{id}/status` | `OperationsOnly` | Bật/tắt chương trình khuyến mãi |
| `GET` | `/v1/operations/reports/system` | `OperationsOnly` | Báo cáo toàn hệ thống lọc theo `facilityId`, `unitTypeId`, `rentalStatus`, `fromDate`, `toDate` (`facilityPerformance`, `unitTypeBreakdown`, `rentalStatusBreakdown`) |
| `GET` | `/v1/operations/reports/system/export` | `OperationsOnly` | Tải xuống file CSV (UTF-8 BOM, mở chuẩn tiếng Việt trên Excel) |

#### B. Thay đổi quyền trên các endpoint cũ (Quan trọng để FE không gặp `403`)

- **`AdminController` (`/api/admin/*`):**
  - `GET/POST/PUT /api/admin/users*`, `POST/DELETE /api/admin/staff-assignments*`, `GET /api/admin/audit-logs`, `GET /api/admin/login-histories`: **Chỉ `SystemAdministrator`**.
  - `GET /api/admin/facilities` & `GET /api/admin/facilities/{id}`: **`OperationsOrAdmin`** (Admin chỉ được **xem** danh sách cơ sở để chọn khi cấu hình Data Access Scope).
  - Các alias cũ `/api/admin/dashboard/overview`, `POST/PUT /api/admin/facilities*`, `PUT /api/admin/pricing/fees`, `/api/admin/pricing/transfer-fees*`, `/api/admin/pricing/cleaning-fees`: **Chuyển sang chỉ `BusinessOperationsManager`** (`Admin` gọi sẽ nhận **`403 Forbidden`**).
- **`ManagerController` (`/api/manager/*`) & `StaffController` (`/api/staff/*`):**
  - `ManagerController` (duyệt chuyển kho, units, map, shifts, tickets, charge proposals, refunds, delinquency, dashboard cơ sở): **Chỉ `FacilityManager`** (`Admin` và `BusinessOperationsManager` bị chặn `403`).
  - `StaffController`: **Chỉ `FacilityStaff` & `FacilityManager`** (`Admin` bị chặn `403`).
  - Các alias `/api/manager/facilities/{id}/pricing/rates*`: cho phép `BusinessOperationsManager` (toàn chuỗi) và `FacilityManager` (chỉ cơ sở được gán, trong khung `PriceRange`).

#### C. 5 `templateCode` Thông Báo Nội Bộ Mới (gửi tới toàn thể Manager & Staff khi đổi giá/phí/chính sách)

Khi `Business Operations Manager` (hoặc `Facility Manager` đối với `FacilityRate`) cập nhật biểu giá/phí/khung giá/chính sách/khuyến mãi, BE tự động lưu DB + đẩy SignalR `NotificationReceived` **nội bộ** tới **tất cả `Facility Manager` & `Facility Staff` đang active** (không tự động gửi thông báo thay đổi giá/phí/khuyến mãi cho Customer theo mặc định; riêng chính sách chỉ gửi Customer khi Operations chủ động chọn `notifyCustomers = true`):
1. `price_rate_updated_internal`
2. `fee_rule_updated_internal`
3. `price_range_updated_internal`
4. `policy_version_published_internal` *(+ `policy_version_published_customer` chỉ khi opt-in `notifyCustomers = true`)*
5. `promotion_launched_internal`

---

## Phần 2: Danh Sách ToDo Chi Tiết Cho Frontend (`SelfstorageSystem-FE`)

### Checklist tổng quan

- [ ] **FE-OPS-01:** Tách hằng số role & capabilities trong `FE/src/constants/roles.js` (tách `OPERATIONS_ROLES` khỏi `MANAGER_ROLES`)
- [ ] **FE-OPS-02:** Tạo service `FE/src/services/api/operationsApi.js` gọi toàn bộ `/v1/operations/*` (kèm helper tải file CSV)
- [ ] **FE-OPS-03:** Tách 3 Shell/Sidebar độc lập trong `FE/src/hooks/useManagementShell.js`, `AdminLayouts.jsx`, `AdminSidebar.jsx`, `AdminTopbar.jsx` và `Header.jsx`
- [ ] **FE-OPS-04:** Thu gọn portal **System Administrator** chỉ còn Users, 5 Roles, Data Access Scope, Audit & Login Histories
- [ ] **FE-OPS-05:** Xây dựng & chuyển các trang thuộc portal **Business Operations Manager** (`/ops-overview`, `/ops-facilities`, `/ops-policies`, `/ops-pricing`, `/ops-promotions`, `/ops-reports`)
- [ ] **FE-OPS-06:** Bổ sung tab/trang **Facility Pricing** cho **Facility Manager** (xem `PriceRange`/`Policies`/`FeeRules` + chỉnh `FacilityRate` cơ sở mình trong khung giá)
- [ ] **FE-OPS-07:** Cập nhật Route Guards trong `App.jsx` & thêm 5 `templateCode` nội bộ vào `notificationConstants.js`
- [ ] **FE-OPS-08:** Kiểm thử phân quyền đầy đủ 5 vai trò (QA Matrix)

---

### Chi tiết từng đầu việc

#### 1. Cập nhật `FE/src/constants/roles.js` *(FE-OPS-01)*
- Bổ sung `USER_ROLES.BUSINESS_OPERATIONS_MANAGER` vào **`ROLE_OPTIONS`** để màn hình Admin gán role hiển thị đủ 5 role (`Customer`, `Facility Staff`, `Facility Manager`, `Business Operations Manager`, `System Administrator`).
- **Tách `OPERATIONS_ROLES` ra khỏi `MANAGER_ROLES`:**
  ```js
  export const OPERATIONS_ROLES = Object.freeze([
    USER_ROLES.BUSINESS_OPERATIONS_MANAGER,
    "businessoperationsmanager",
    "operations",
  ]);

  export const MANAGER_ROLES = Object.freeze([
    USER_ROLES.FACILITY_MANAGER,
    USER_ROLES.MANAGER,
  ]);
  ```
- Cập nhật `getDefaultRouteForUser(user)`:
  - `OPERATIONS_ROLES` -> `"/ops-overview"`
  - `ADMIN_ROLES` -> `"/admin-users"` (vì `/admin-overview` KPI doanh thu đã chuyển sang Operations)
  - `MANAGER_ROLES` -> `"/manager-dashboard"`
  - `STAFF_ROLES` -> `"/staff-dashboard"`
  - Mặc định -> `"/home"`
- Bổ sung constants `CAPABILITIES` mới khớp với `CapabilitiesService.cs`: `operations:dashboard`, `operations:facilities_manage`, `operations:policies_manage`, `pricing:ranges_manage`, `pricing:ranges_view`, `pricing:fees_manage`, `policies:view`, `reports:system_view`, `reports:system_export`, `admin:users_manage`, `admin:roles_manage`, `admin:staff_assignments`, `admin:audit_logs`, `admin:login_histories`.

#### 2. Tạo `FE/src/services/api/operationsApi.js` *(FE-OPS-02)*
- Dùng `apiClient` + `unwrap` / `unwrapRequired`:
  - **Facilities:** `getFacilities(params)`, `getFacilityDetail(id)`, `createFacility(body)`, `updateFacility(id, body)`, `updateFacilityStatus(id, body)`
  - **Policies:** `getPolicies(params)`, `createPolicy(body)`
  - **Price Ranges & Rates:** `getPriceRanges(params)`, `upsertPriceRange(body)`, `getRates(params)`, `upsertRate(body)`, `bulkSyncRates(body)`
  - **Fees:** `getFees(params)`, `upsertFee(body)`, `getTransferFeeOverview(effectiveOn)`, `upsertTransferProcessingFee(body)`, `upsertCleaningFee(body)`
  - **Promotions:** `getPromotions(params)`, `createPromotion(body)`, `updatePromotionStatus(id, body)`
  - **Dashboard & Reports:** `getDashboardOverview()`, `getSystemReport(params)`, `exportSystemReportCsv(params)` (dùng `responseType: "blob"`, trích tên file từ header `Content-Disposition`, kích hoạt download `.csv`).

#### 3. Tách Shell & Sidebar cho 3 nhóm quản trị trong `useManagementShell.js` & `AdminLayouts.jsx` *(FE-OPS-03)*
- Trong `useManagementShell.js`, thêm `isOperations = hasAnyRole(userRoles, OPERATIONS_ROLES)` tách biệt hoàn toàn với `isAdmin` và `isManager`:
  - **`isAdmin` (System Administration — badge `SYS-ADMIN`):**
    1. `Users & Roles` -> `/admin-users`
    2. `Audit & Login Logs` -> `/admin-audit-log`
    *(Gỡ bỏ `admin-overview`, `admin-facilities`, `admin-pricing` khỏi sidebar Admin; Admin không gọi `GET /api/admin/dashboard/overview` nữa để tránh `403`!)*
  - **`isOperations` (Business Operations Console — badge `SYS-OPS`):**
    1. `Operations Overview` -> `/ops-overview`
    2. `Facilities Management` -> `/ops-facilities`
    3. `Rental Policies` -> `/ops-policies`
    4. `Price Ranges, Rates & Fees` -> `/ops-pricing`
    5. `Promotions & Fee Waivers` -> `/ops-promotions`
    6. `System Reports & Export` -> `/ops-reports`
  - **`isManager` (Facility Manager Console — badge `FACILITY`):**
    - Giữ nguyên 2 nhóm `OPERATIONS` (`Dashboard`, `Units & Layout`, `Transfers`, `Shifts`, `Tickets`, `Expiring & Move-out`, `Staff & Customers`) và `FINANCE` (`Fee Approvals`, `Refund Approvals`, `Agreements`, `Overdue`), **bổ sung thêm item `Facility Pricing` -> `/manager-pricing`**.
- Cập nhật `AdminSidebar.jsx`, `AdminTopbar.jsx` và `Header.jsx`:
  - Logo link theo role (`isAdmin ? "/admin-users" : isOperations ? "/ops-overview" : "/manager-dashboard"`).
  - Trong `Header.jsx` dropdown avatar: bổ sung link `"Business Operations"` -> `/ops-overview` khi user có `OPERATIONS_ROLES`, tách khỏi link `Admin` và `Manager`.
  - Trong `AdminLayouts.jsx`: chỉ hiển thị `<FacilitySwitcher />` khi `isManagerRoute` (`isManager`), **không** hiển thị `FacilitySwitcher` cho `isOperations` hoặc `isAdmin`.

#### 4. Chỉnh lại portal System Administrator *(FE-OPS-04)*
- Trang `/admin-users`:
  - Modal tạo user & modal sửa roles: thêm tùy chọn **`Business Operations Manager`** (`business_operations_manager`).
  - Khi gán phạm vi cơ sở (`staff-assignments`), giữ nguyên gọi `GET /api/admin/facilities` (BE đã cho phép `OperationsOrAdmin` read-only), và ẩn nút gán cơ sở khi user chỉ có role `business_operations_manager` hoặc `system_administrator` (vì 2 role này không gắn 1 chi nhánh cố định).
- Trang `/admin-audit-log`: giữ nguyên tra cứu `GET /api/admin/audit-logs` và `GET /api/admin/login-histories` (có thể thêm filter role `business_operations_manager` trong dropdown).

#### 5. Xây dựng / Chuyển các màn hình của Business Operations Manager *(FE-OPS-05)*
- **`/ops-overview` (tái sử dụng `AdminOverview` cũ, đổi API sang `/v1/operations/dashboard/overview`):** Hiển thị tổng doanh thu toàn chuỗi, tỷ lệ lấp đầy, số cơ sở hoạt động, biểu đồ hiệu suất từng cơ sở.
- **`/ops-facilities` (chuyển từ `AdminFacilities` cũ sang dùng `operationsApi`):** Danh sách toàn bộ cơ sở + CRUD + đổi trạng thái `active`/`inactive`/`maintenance`.
- **`/ops-policies` (Trang mới — `OperationsPoliciesPage.jsx`):**
  - **Khối cấu hình nhanh "Giới hạn chuyển đổi kho" *(mới — gọi `/v1/operations/policies/transfer-limits`)*:**
    - `GET /v1/operations/policies/transfer-limits?effectiveOn=YYYY-MM-DD` *(Manager xem read-only tại `/manager-pricing` tab Policies; Admin/Staff/Customer bị chặn `403`)*.
    - Hiển thị badge nguồn cấu hình (`source`: `"policy_version"` đang áp dụng từ DB vs `"app_settings_default"` mặc định `RentalSettings`), ngày hiệu lực (`validFrom` / `validTo`), 4 thông số hiện hành, bảng lịch sử phiên bản (`versions`) và bảng `auditHistory` (`actorEmail`, `action`, `reason`, `oldValues`/`newValues`, `occurredAt`).
    - Form **`PUT /v1/operations/policies/transfer-limits`** *(chỉ `business_operations_manager`)*:
      - `maxTransfersPerAgreement` *(bắt buộc, `0–100`; đặt `0` = tạm ngưng hỗ trợ chuyển kho toàn hệ thống)*.
      - `maxTransferReschedules` *(tùy chọn, `0–50`; bỏ trống giữ nguyên giá trị hiệu lực hiện tại)*.
      - `maxTransferTransitDays` *(tùy chọn, `0–90`; bỏ trống giữ nguyên)*.
      - `transferRescheduleCutoffHours` *(tùy chọn, `0–168`; bỏ trống giữ nguyên)*.
      - `validFrom` *(tùy chọn `YYYY-MM-DD`, mặc định hôm nay theo `Asia/Ho_Chi_Minh`; chọn ngày tương lai để hẹn lịch áp dụng — BE tự đóng `validTo` bản trước)*, `validTo` *(tùy chọn, phải `> validFrom`)*.
      - `reason` *(bắt buộc, tối đa `255` ký tự — lưu vào audit log)*.
      - `notifyCustomers` *(checkbox, mặc định `false`; vẫn luôn thông báo nội bộ Manager & Staff)*.
    - Mã lỗi cần xử lý: `422 Operations.TransferLimitReasonRequired`, `422 Operations.InvalidTransferLimitValue`, `422 Operations.InvalidDates`, `409 Operations.PolicyPeriodOverlaps`, `403 Forbidden`.
    - **Lưu ý DB:** nhớ chạy `DB/Migration_Extend_PolicyVersionTypes.sql` (idempotent, mở rộng CHECK `policy_type` thêm `unit_return`, `fee_waiver`, `transfer`; đã đồng bộ vào `CleanInstall.sql`).
  - Lọc theo `policyType` (`rental_terms`, `deposit`, `renewal`, `cancellation`, `unit_return`, `overdue`, `fee_waiver`, `transfer`) và `effectiveOn`.
  - Form "Ban hành phiên bản chính sách mới" (`POST /v1/operations/policies`): chọn `policyType`, nhập `version` (vd `2026.2`), editor JSON (hoặc form cấu trúc cho các key phổ biến như `basic_cleaning_included`, `deposit_months`, `grace_days`, `late_fee_percent`), chọn `validFrom`/`validTo`, checkbox `notifyCustomers` (mặc định `true`).
- **`/ops-pricing` (nâng cấp từ `AdminPricing` cũ sang `operationsApi` với 3 tab rõ ràng):**
  - **Tab 1 — Khung giá sàn–trần (`PriceRange`):** Bảng khung giá theo `UnitType` + modal tạo/cập nhật (`PUT /v1/operations/price-ranges`, validate `maxMonthlyRate >= minMonthlyRate`).
  - **Tab 2 — Biểu giá theo cơ sở (`FacilityRate`):** Lọc theo cơ sở / loại kho + chỉnh giá / bulk-sync (hiển thị gợi ý khoảng giá sàn–trần hiện hành).
  - **Tab 3 — Biểu phí hệ thống (`FeeRule`):** Phí xử lý chuyển cơ sở (`PUT /v1/operations/pricing/transfer-processing-fee`), phí vệ sinh kho cũ theo `UnitType` (`PUT /v1/operations/pricing/cleaning-fees`), phí quá hạn / hư hỏng / mất chìa (`PUT /v1/operations/pricing/fees`), kèm bảng lịch sử kiểm toán `auditHistory`.
- **`/ops-promotions` (Trang mới — `OperationsPromotionsPage.jsx`):**
  - Danh sách chương trình ưu đãi / mã giảm giá (`GET /v1/operations/promotions`).
  - Modal tạo mới (`POST /v1/operations/promotions`: `code`, `name`, `discountType` `percentage`/`fixed`, `discountValue`, `maxDiscountAmount`, `usageLimit`, `perCustomerLimit`, `validFrom`, `validTo`, `rules` theo facility / unit_type / minimum_months) + nút bật/tắt trạng thái (`PUT /v1/operations/promotions/{id}/status`).
- **`/ops-reports` (Trang mới — `OperationsReportsPage.jsx`):**
  - Bộ lọc: Cơ sở (`facilityId`), Loại kho (`unitTypeId`), Trạng thái hợp đồng (`rentalStatus`), Khoảng ngày (`fromDate`, `toDate`).
  - 3 khối bảng/biểu đồ từ `GET /v1/operations/reports/system`:
    1. KPI tổng (`totalRevenue`, `overallOccupancyRatePercent`, `totalUnits`, `occupiedUnits`, `availableUnits`, `overdueAgreements`).
    2. Bảng `facilityPerformance` (so sánh hiệu suất, tỷ lệ lấp đầy & doanh thu từng cơ sở).
    3. Bảng `unitTypeBreakdown` & `rentalStatusBreakdown`.
  - Nút **"Xuất báo cáo CSV"** gọi `GET /v1/operations/reports/system/export` theo đúng bộ lọc đang chọn.

#### 6. Bổ sung màn hình Facility Pricing cho Facility Manager *(FE-OPS-06)*
- Tạo `/manager-pricing` (`ManagerPricingPage.jsx`) gắn vào sidebar Manager:
  - Hiển thị khung giá `PriceRange` hiệu lực (read-only từ `GET /v1/operations/price-ranges`) và danh sách biểu giá `FacilityRate` của **đúng `activeFacility.id`**.
  - Cho phép Manager chỉnh `FacilityRate` (`PUT /api/manager/facilities/{facilityId}/pricing/rates`) kèm hint trực quan `"Giá thuê phải nằm trong khung [Min - Max] VNĐ do Business Operations Manager quy định"`; nếu BE trả `422 Operations.PriceOutsideRange`, hiển thị rõ thông báo lỗi.
  - Tab read-only xem `FeeRules` (`GET /api/manager/pricing/fees`), `Policies` (`GET /v1/operations/policies`) & `Transfer Limits` (`GET /v1/operations/policies/transfer-limits`) để Manager tra cứu khi tư vấn khách.

#### 7. Route Guards (`App.jsx`) & Notification Mapping *(FE-OPS-07)*
- Trong `App.jsx`:
  - Bảo vệ `/admin-users`, `/admin-audit-log` chỉ cho `ADMIN_ROLES`.
  - Bảo vệ `/ops-overview`, `/ops-facilities`, `/ops-policies`, `/ops-pricing`, `/ops-promotions`, `/ops-reports` chỉ cho `OPERATIONS_ROLES`.
  - Bảo vệ `/manager-*` chỉ cho `MANAGER_ROLES` (không còn để `ADMIN_ROLES` hay `OPERATIONS_ROLES` đi vào màn hình duyệt chuyển kho/vận hành chi nhánh).
- Cập nhật `FE/src/constants/notificationConstants.js` (theo `NOTIFICATION_BE_REPORT_AND_FE_TODO.md`): bổ sung mapping hiển thị & deep-link cho 5 `templateCode` nội bộ mới (`price_rate_updated_internal`, `fee_rule_updated_internal`, `price_range_updated_internal`, `policy_version_published_internal`, `promotion_launched_internal`) -> click vào mở `/manager-pricing` (với Manager) hoặc `/notifications` (với Staff).

#### 8. Checklist QA Nghiệm Thu 5 Vai Trò *(FE-OPS-08)*
1. **Login `operations@gmail.com` / `1`:** Tự động vào `/ops-overview`; tạo được Policy `deposit`/`overdue`/`fee_waiver`, chỉnh `PriceRange`, chỉnh phí chuyển cơ sở/vệ sinh, xem & xuất CSV báo cáo toàn hệ thống; gõ tay URL `/admin-users` hoặc `/manager-transfer-requests` bị chặn chuyển hướng / không thao tác được.
2. **Login `admin@gmail.com` / `1`:** Tự động vào `/admin-users`; tạo user mới với role `Business Operations Manager`, gán `Staff`/`Manager` vào cơ sở (vẫn xem được dropdown Facilities), xem Audit Logs & Login Histories; không thấy menu Facilities CRUD / Pricing / Reports và bị chặn nếu truy cập `/ops-*` hoặc `/manager-*`.
3. **Login `manager@gmail.com` / `1`:** Duyệt được yêu cầu chuyển kho tại cơ sở mình; chỉnh được `FacilityRate` trong khung `PriceRange` cho cơ sở mình (ngoài khung báo lỗi `422`); nhận chuông thông báo nội bộ ngay lập tức khi `operations@gmail.com` đổi giá / phí / chính sách.
4. **Login `staff@gmail.com` / `1`:** Nhận chuông thông báo nội bộ khi `operations@gmail.com` đổi biểu giá/phí/chính sách để nắm thông tin tư vấn khách; thực hiện trọn vẹn check-in, move-out, ticket.
5. **Login Customer:** Nhận thông báo đổi giá/phí/chính sách/khuyến mãi kèm ngày áp dụng `ValidFrom`; đặt kho, thanh toán PayOS, chuyển kho và gửi ticket hoạt động bình thường.
