# Hướng Dẫn Tổng Hợp Tích Hợp FE (DB Setup, Thứ Tự Ưu Tiên & Chia Việc 2 FE)

> **Cập nhật:** 2026-12-05  
> **Đối tượng:** 2 lập trình viên Frontend (`FE-A` & `FE-B`) tích hợp repo `SelfstorageSystem-FE` với `SelfStorageSystem-BE` (`main` — đã gộp đầy đủ 5-role RBAC, Notification Core, Nhóm 1–7 và Dynamic Transfer Limits).  
> **Mục tiêu:** Cài DB đúng ngay từ đầu, tránh lỗi `403 Forbidden` do lệch quyền cũ/mới, tối đa hóa làm song song và **giảm thiểu Git merge conflict**.

---

## 1. BẮT BUỘC LÀM TRƯỚC: Chạy Database Nào Đầu Tiên?

Không chạy hàng loạt file `DB/Migration_*.sql` lẻ tẻ. Toàn bộ schema EF Core (**64 bảng `[core]`**, 5 sequences, 35 triggers, 3 stored procedures) và mọi migration đã được gộp sẵn vào **đúng 2 file**:

### Bước 1 — Tạo mới hoàn toàn DB (chạy 1 lần đầu trên máy local)
- Mở file **[`DB/SelfStoragePRN222_SQLServer_Full.sql`](../DB/SelfStoragePRN222_SQLServer_Full.sql)** trong SSMS → bấm **`F5` (Execute)**.
- File này tự drop/tạo mới `[SelfStoragePRN222]` với đủ:
  - **64 bảng `[core]`** (gồm `pricing_configs`, `storage_categories`, 13 cột `custom_*`/`grid_*` trên `storage_units`, `stored_items` có verification, `shift_swap_requests`, `compensation_claims`/`_items`/`_evidences`, `notifications.read_at`, `unit_transfer_requests` snapshot phí & `support_ticket_id`).
  - **5 vai trò chuẩn SWP391** (có `business_operations_manager`).
  - `policy_versions.policy_type` đã mở rộng thêm `unit_return`, `fee_waiver`, `transfer`.
  - `fee_rules` mặc định (`CROSS_FACILITY_PROCESSING_FEE = 150.000đ` + 8 rule `OLD_UNIT_CLEANING_UT_1..8`).
  - **7 tài khoản test** + 2 cơ sở (HCM & Hà Nội) + `access_points` + ca trực `checked_in` hôm nay.
- **Kết quả đúng:** tab Messages in `SelfStoragePRN222 FULL installation completed successfully (64 tables, 5 roles, 7 test accounts).` và **không có dòng lỗi đỏ**.

### Bước 2 — Reset & seed dữ liệu demo gọn / deploy hosting *(tùy chọn, nên chạy khi test thanh toán giá nhỏ)*
- Mở file **[`DB/Setup_Deploy_Seed.sql`](../DB/Setup_Deploy_Seed.sql)** trong SSMS → bấm **`F5`**.
- **Khi nào dùng:**
  - Muốn giá test **`1.000đ – 2.000đ`** (tiện test QR PayOS/SePay thật), **40 ô kho** (`20` ô/cơ sở: `A-101..A-110`, `B-101..B-110`), và **1 hợp đồng quá hạn đúng 1 ngày** (`AGR-HCM-OVERDUE-01`).
  - Hoặc khi reset dữ liệu giao dịch trên **hosting (vd Somee)** không có quyền `DROP DATABASE`.
- An toàn để chạy lại nhiều lần (idempotent), tự xác thực **`WITH CHECK CHECK CONSTRAINT ALL`** (`0` FK/CHECK untrusted).

> *Ghi chú:* File [`DB/SelfStoragePRN222_SQLServer_CleanInstall.sql`](../DB/SelfStoragePRN222_SQLServer_CleanInstall.sql) dành cho bộ test BE tự động (`Phase3Group1SkepticVerificationTests`) — cũng đã đồng bộ đủ 64 bảng nhưng **không** chứa 7 tài khoản `@gmail.com` mật khẩu `1`; FE nên chạy **`Full.sql`**.

### Danh sách 7 tài khoản test *(TẤT CẢ mật khẩu là `1`)*

| Email | Mật khẩu | Role (`code`) | SĐT | Phạm vi |
| :--- | :-: | :--- | :--- | :--- |
| `admin@gmail.com` | `1` | `system_administrator` | `0909000001` | Chỉ IAM: Users, gán 5 Role, Staff-Facility Assignments, Audit Logs, Login History |
| `operations@gmail.com` | `1` | `business_operations_manager` | `0909000006` | Toàn hệ thống: Facilities, Policies, **Transfer Limits**, Price Ranges, Fees, Promotions, Reports, Peak Hours, Shifts, **Duyệt cuối & chi trả Compensation Claim** |
| `manager@gmail.com` | `1` | `facility_manager` | `0909000002` | Cơ sở Thủ Đức (HCM) |
| `manager1@gmail.com` | `1` | `facility_manager` | `0909000004` | Cơ sở Cầu Giấy (Hà Nội) |
| `staff@gmail.com` | `1` | `facility_staff` | `0909000003` | Cơ sở Thủ Đức *(đã check-in ca hôm nay)* |
| `staff1@gmail.com` | `1` | `facility_staff` | `0909000005` | Cơ sở Cầu Giấy *(đã check-in ca hôm nay)* |
| `customer@gmail.com` | `1` | `storage_customer` | `0901234567` | Khách hàng *(có HĐ quá hạn `A-101` nếu chạy `Setup_Deploy_Seed.sql`)* |

### Kiểm tra nhanh trước khi code FE
1. Đảm bảo BE trỏ đúng connection string trong `BE/SelfStorageSystem/appsettings.Local.json` (LocalDB: `Server=(localdb)\MSSQLLocalDB;Database=SelfStoragePRN222;...`).
2. Chạy BE và thử `POST /api/v1/auth/login` với `operations@gmail.com` / `1` → nhận JWT có role `business_operations_manager`.

---

## 2. Quy Tắc Đọc Tài Liệu (Tránh Dính `403` Do Tài Liệu Cũ)

Một số tài liệu ToDo được viết theo thứ tự thời gian trước khi các PR sau mở rộng/tách quyền. **Khi có khác biệt, luôn ưu tiên bản mới hơn sau đây:**

1. **Phí chuyển cơ sở & phí vệ sinh kho cũ (`GROUP1` cũ ghi `Admin`):**  
   → Đã chuyển sang **`business_operations_manager` (`OperationsOnly`)** qua `/v1/operations/pricing/transfer-processing-fee` và `/v1/operations/pricing/cleaning-fees`. **`Admin` gọi sẽ nhận `403 Forbidden`.**
2. **Duyệt yêu cầu chuyển kho (`GROUP1` cũ ghi `Manager` hoặc `Admin`):**  
   → Chỉ **`facility_manager` cơ sở nguồn** (`PUT /api/manager/transfer-requests/{id}/decide`). **`Admin` và `Operations` gọi sẽ nhận `403`.**
3. **7 API phân ca & danh sách nhân sự (`BUSINESS_OPERATIONS` cũ ghi chỉ `FacilityManager`):**  
   → Đã mở dùng chung cho **cả `business_operations_manager` và `facility_manager`** (`/api/operations/facilities/{id}/shift*` + alias `/api/manager/facilities/{id}/shift*`). **`Admin` gọi sẽ nhận `403`.**
4. **Giới hạn chuyển kho (`MaxTransfersPerAgreement`):**  
   → Không còn chỉ chỉnh trong `appsettings`; `business_operations_manager` chỉnh trực tiếp qua **`PUT /v1/operations/policies/transfer-limits`** (xem `BUSINESS_OPERATIONS_MANAGER_AND_RBAC_FE_TODO.md`).
5. **Thống kê giờ cao điểm (`GROUP7`):**  
   → Ngoài `access_events` (`grantedCount`/`deniedCount`), API đã có thêm **`checkInCount`, `checkOutCount`, `totalCheckInCount`, `totalCheckOutCount`, `peakCheckInSlot`, `peakCheckOutSlot`**.

---

## 3. Trả Lời Nhanh: Làm `Business Operations Manager` Hay `Notification` Trước?

- **Chốt: Làm `Business Operations Manager & RBAC 5 role` (phần nền móng) TRƯỚC!**
  - **Vì sao?** Đây là **breaking change toàn hệ thống** (`roles.js`, `AppRoutes.jsx`, `useManagementShell.js`, `ManagerFacilityContext.jsx`, `Header.jsx`). Nếu chưa tách 3 nhóm role `ADMIN_ROLES` / `OPERATIONS_ROLES` / `FACILITY_MANAGER_ROLES`, đăng nhập `admin@gmail.com` hoặc `operations@gmail.com` sẽ bị `403` liên hoàn ở dashboard, pricing, facilities, shifts và transfer polling.
  - Ngoài ra, **Notification** cần **bản đồ route cuối cùng** của 5 role để gắn deep-link (nhất là 5 template nội bộ của `operations` trỏ sang `/manager-pricing`, `/notifications` và ticket khẩn của Nhóm 6).
- **Nhưng `FE-B` KHÔNG cần ngồi chờ!** Tầng **Notification Core** (`notificationApi.js`, `notificationConstants.js`, `NotificationContext.jsx`, SignalR client, `NotificationBell.jsx`, `NotificationsPage.jsx`) **độc lập hoàn toàn** với `roles.js`/`AppRoutes.jsx` → **`FE-B` làm song song ngay từ Ngày 1**, sau khi `FE-A` merge PR nền móng RBAC thì `FE-B` rebase và gắn Bell + deep-link vào layout.

### Sơ đồ phụ thuộc giữa các ToDo

```mermaid
flowchart LR
    DB["Bước 0: Chạy Full.sql + Setup_Deploy_Seed.sql"]
    RBAC["P0: RBAC 5 Role Core (roles, routes, shell, context)"]
    NOTIF["P0: Notification Core (API, SignalR, Bell, Inbox)"]
    OPS["P1: Ops Screens + Dynamic Transfer Limits"]
    G1["P1: Group 1 Transfer Fee + 1-side Approve"]
    G4["P1: Group 4 Stored Items + Fix PIN Unlock Bug"]
    G5["P1: Group 5 Shift Swap 1-1"]
    G6["P1: Group 6 Check-in Coverage + Urgent Ticket"]
    G7["P2: Group 7 Peak Hours + Check-in/out"]
    G3["P2: Group 3 Compensation Claim (Option A)"]

    DB --> RBAC
    DB --> NOTIF
    RBAC --> NOTIF
    RBAC --> OPS
    RBAC --> G1
    RBAC --> G5
    RBAC --> G7
    RBAC --> G3
    OPS --> G1
    NOTIF --> G6
    G4 --> G7
    G4 --> G3
```

---

## 4. Danh Mục & Thứ Tự Ưu Tiên Toàn Bộ 8 File ToDo

| Thứ tự | Ưu tiên | Tài liệu ToDo | Phụ thuộc cứng | Lý do xếp hạng |
| :-: | :-: | :--- | :--- | :--- |
| **1** | **P0** | [BUSINESS_OPERATIONS_MANAGER_AND_RBAC_FE_TODO.md](./BUSINESS_OPERATIONS_MANAGER_AND_RBAC_FE_TODO.md) *(phần Core)* | DB `Full.sql` | Bỏ chặn `403` toàn app, tách 5 role & mở console Operations |
| **2** | **P0** | [NOTIFICATION_BE_REPORT_AND_FE_TODO.md](./NOTIFICATION_BE_REPORT_AND_FE_TODO.md) | DB `Full.sql` *(gắn deep-link sau #1)* | Dùng chung trên header của cả 5 role; cần sẵn cho G1, G6, Ops |
| **3** | **P1** | [BUSINESS_OPERATIONS_MANAGER_AND_RBAC_FE_TODO.md](./BUSINESS_OPERATIONS_MANAGER_AND_RBAC_FE_TODO.md) *(phần Screens + Transfer Limits)* | #1 | Hoàn thiện `/ops-policies` (gồm chỉnh giới hạn chuyển kho động), `/ops-pricing`, `/ops-promotions`, `/ops-reports`, `/manager-pricing` |
| **4** | **P1** | [GROUP1_TRANSFER_FEE_REPORT_AND_FE_TODO.md](./GROUP1_TRANSFER_FEE_REPORT_AND_FE_TODO.md) | #1, #3 *(đọc lưu ý mục 2)* | Luồng thu tiền & đồng thuận phí chuyển kho + duyệt 1 phía |
| **5** | **P1** | [GROUP4_STORED_ITEMS_HISTORY_AND_VERIFICATION_FE_TODO.md](./GROUP4_STORED_ITEMS_HISTORY_AND_VERIFICATION_FE_TODO.md) | DB `Full.sql` | Có **bug UX cần sửa sớm** ở `CustomerStoragePass.jsx:435` *(tách Inventory khỏi nhập PIN để không làm nhiễu thống kê G7)* |
| **6** | **P1** | [GROUP6_CHECKIN_SHIFT_COVERAGE_FE_TODO.md](./GROUP6_CHECKIN_SHIFT_COVERAGE_FE_TODO.md) | #2 | Cảnh báo lịch trực khi đặt kho + gửi ticket check-in khẩn (`429` anti-spam) |
| **7** | **P1/P2** | [GROUP5_STAFF_SHIFT_SWAP_FE_TODO.md](./GROUP5_STAFF_SHIFT_SWAP_FE_TODO.md) | #1 | Đổi ca ngang 1-1 (2 cấp: peer accept → manager approve) |
| **8** | **P2** | [GROUP7_PEAK_ACCESS_HOURS_FE_TODO.md](./GROUP7_PEAK_ACCESS_HOURS_FE_TODO.md) | #1, #5 *(khuyến nghị)* | Biểu đồ 6 slot 4h (`access_events` + `checkInCount`/`checkOutCount`, SVG/CSS không cần cài chart lib) |
| **9** | **P2** | [GROUP3_COMPENSATION_CLAIM_FE_TODO.md](./GROUP3_COMPENSATION_CLAIM_FE_TODO.md) | #1, #5 *(reuse `stored_items`)* | Luồng bồi thường 5 role độc lập khỏi `Refunds` (Phương án A: Operations duyệt cuối & chi trả) |

---

## 5. Kế Hoạch Chia Việc Song Song Cho 2 FE (`FE-A` & `FE-B`)

Nguyên tắc chia:
- **`FE-A` (Management / Operations / Admin / Shifts Owner):** phụ trách shell quản trị, console `Admin`, `Business Operations Manager`, `Facility Manager` (pricing, shifts, analytics, duyệt cuối).
- **`FE-B` (Customer / Staff / Notification / Support Owner):** phụ trách Notification inbox/SignalR, toàn bộ flow `Customer` & `Staff` (checkout, transfer quote, stored items, check-in khẩn, tạo claim).

### Wave 1 — Nền móng & Bỏ chặn `403` *(P0 — Merge PR nhỏ càng sớm càng tốt)*

| `FE-A` (Branch: `feat/fe-rbac-5-roles-core`) | `FE-B` (Branch: `feat/fe-notification-core`) |
| :--- | :--- |
| • Tách `OPERATIONS_ROLES`, `FACILITY_MANAGER_ROLES`, `ADMIN_ROLES` + thêm `business_operations_manager` vào `ROLE_OPTIONS` (`roles.js`).<br>• Cập nhật `AppRoutes.jsx` (guard chuẩn 5 role; bỏ `ADMIN_ROLES` khỏi `/manager-shifts`).<br>• Cập nhật `useManagementShell.js` (3 sidebar riêng: Admin / Operations / Manager).<br>• Sửa `ManagerFacilityContext.jsx`: nhánh `isOperations` nạp từ `GET /operations/facilities` và **tắt polling `getTransferRequests`**. <br>• Tạo `operationsApi.js`, sửa `/admin-users` + `/admin-audit-log`, `/ops-overview`, `/ops-facilities`. | • Tạo `notificationApi.js` (`/v1/notifications`, `unread-count`, `read`, `read-all`).<br>• Tạo `notificationConstants.js` (mapping 29+ `templateCode` gồm 5 template nội bộ PR #5 & `urgent_check_in_assistance_facility` G6).<br>• Tạo `NotificationContext.jsx` + kết nối SignalR `/hubs/notifications` (chống mất tin khi F5).<br>• Dựng component `NotificationBell.jsx` + trang `NotificationsPage.jsx` *(tạm chưa sửa `Header.jsx`/`AppRoutes.jsx` để tránh conflict với `FE-A`)*. |

> **Sync Point #1:** `FE-A` merge PR nền móng RBAC trước → `FE-B` rebase `main`, gắn `NotificationBell` vào `Header.jsx`/`AdminTopbar.jsx`, đăng ký `/notifications` trong `AppRoutes.jsx` và chốt toàn bộ deep-link 5 role → merge PR Notification.

---

### Wave 2 — Chính sách giá/phí, Chuyển kho & Hàng lưu kho *(P1 — Song song 100%)*

| `FE-A` (Branch: `feat/fe-ops-policies-pricing-reports`) | `FE-B` (Branch: `feat/fe-customer-transfer-and-stored-items`) |
| :--- | :--- |
| • Hoàn thiện `/ops-policies` *(gồm **khối chỉnh động Giới hạn chuyển kho** `GET/PUT /v1/operations/policies/transfer-limits` + bảng `versions` & `auditHistory`)*.<br>• Hoàn thiện `/ops-pricing` *(3 tab: `PriceRange`, `FacilityRate`, `FeeRule` gồm phí chuyển cơ sở & phí vệ sinh kho cũ `facilityId: null` của G1)*.<br>• Dựng `/ops-promotions`, `/ops-reports` (+ export CSV UTF-8 BOM).<br>• Dựng `/manager-pricing` (xem khung giá, chỉnh `FacilityRate` trong khung, tab read-only `FeeRules` / `Policies` / `Transfer Limits`).<br>• Cập nhật `ManagerTransferRequests.jsx` (G1: hiển thị snapshot `feeLines`, chặn duyệt khi chưa `customerAcceptedAt`, chỉ Manager cơ sở nguồn). | • **G1 phần Customer:** cập nhật flow preview & tạo transfer (`feeLines` tách dòng, `acceptFeeQuote`, nút `POST .../accept-fees`, xử lý lỗi `422` khi thiếu rule).<br>• **G4 (SỬA SỚM):** tách phần xem `Inventory (storedItems)` khỏi `{isUnitUnlocked ? ...}` trong `CustomerStoragePass.jsx:435` *(ngừng bắt khách nhập PIN khi chỉ xem danh sách đồ)*.<br>• **G4 phần Customer:** bỏ mọi quota theo loại kho, hiển thị badge `verified`/`unverified`, modal lịch sử thay đổi `items/history`, xem `storedItemsSnapshot` trong chi tiết ticket.<br>• **G4 phần Staff/Manager:** xem danh sách đồ theo hợp đồng + nút **Xác minh thực tế** (chỉ khi có `Inspection completed`). |

> **Sync Point #2:** Cả 2 merge độc lập (gần như **0 file trùng nhau**!).

---

### Wave 3 — Ca trực, Giờ cao điểm & Check-in an toàn *(P1/P2 — Song song 100%)*

| `FE-A` (Branch: `feat/fe-shifts-swap-and-peak-hours`) | `FE-B` (Branch: `feat/fe-checkin-shift-coverage-escalation`) |
| :--- | :--- |
| • **G5 (`Shift Swap 1-1`):** UI Staff tạo yêu cầu đổi ngang 1-1 (hiện cutoff động theo BE), danh sách lời mời đồng nghiệp chấp thuận/từ chối (`peer_accepted`/`peer_rejected`), và tab Manager duyệt/từ chối trong `ManagerShifts.jsx`.<br>• **G7 (`Peak Access Hours`):** tạo `PeakAccessHoursPanel.jsx` (biểu đồ stacked bar bằng **SVG/CSS + Tailwind**, `package.json` chưa có chart lib) với toggle **Ra/vào kho (`granted`/`denied`)** vs **Tại quầy (`checkInCount`/`checkOutCount`)**, badge `effectiveTimezone` *(không dịch giờ theo browser)*, 4 cột nhân sự thực tế, CTA *"Điều chỉnh phân ca"*.<br>• Nhúng `PeakAccessHoursPanel` vào `ManagerDashboard.jsx`, `ManagerShifts.jsx` và `/ops-overview` *(cả `FE-A` làm G5 + G7 nên không conflict `ManagerShifts.jsx`!)*. | • **G6 (`Check-in Shift Coverage`):** thêm `getFacilityShiftCoverage` vào `catalogApi.js` và `requestUrgentCheckInAssistance` vào `customerSupportService.js`.<br>• Flow báo giá/đặt kho (`usePaymentCheckout.js`, `CustomerPaymentCheckout.jsx`): banner vàng khi `hasAssignedShiftOnDate === false`, hiện khung giờ ca trực dự kiến `shiftsOnDate`.<br>• Màn đặt chỗ/vé nhận kho (`CustomerReservationDetail.jsx`, `CustomerAccessControl.jsx`, `CustomerStoragePass.jsx`): 2 badge tách bạch *(Lịch trực ngày nhận kho vs Hiện có Staff trực)* + nút **Yêu cầu hỗ trợ check-in khẩn** khi `hasActiveStaffOnShiftNow === false`, xử lý `429` cooldown/quota & `409`.<br>• **Tuyệt đối không** tạo nút tự check-in, remote check-in hay mở PIN trước check-in.<br>• Highlight đỏ ticket `[URGENT CHECK-IN]` trong `ManagerTicketsPage.jsx` & `StaffDashboard.jsx`. |

> **Sync Point #3:** Merge G5+G7 và G6.

---

### Wave 4 — Bồi thường hàng hóa (`Compensation Claim` — G3, Phương án A) *(P2 — Song song)*

| `FE-A` (Branch: `feat/fe-compensation-management`) | `FE-B` (Branch: `feat/fe-compensation-customer-staff`) |
| :--- | :--- |
| • Dựng `ManagerCompensationClaims.jsx` *(tách riêng khỏi `ManagerRefundApprovals.jsx`)*: xem items (`hasUnverifiedItems`), snapshot, chứng cứ, biên bản Staff, form đánh giá thủ công (`assessedAmount`, `offsetProposedAmount`, `readyForFinalApproval`) — **KHÔNG có nút duyệt cuối**.<br>• Dựng `OperationsCompensationClaims.jsx`: lọc toàn hệ thống, nút **Duyệt cuối / Từ chối / Trả đánh giá lại** *(chặn duyệt nếu `offsetConsentStatus === "pending_customer_consent"`)*, form **Ghi nhận chi trả** (1 lần / nhiều đợt `partially_settled` → `settled` / `0đ` cấn trừ 100%, bắt buộc chứng từ UNC).<br>• Dựng `AdminCompensationAudit.jsx`: **chỉ đọc** danh sách, 4 khoản tiền tách bạch & `auditTrail`. | • Tạo trước `FE/src/api/compensationClaimService.js` *(push commit nhỏ hoặc PR đầu tiên cho `FE-A` dùng chung; tái sử dụng `mediaService.js`)* .<br>• Dựng `CustomerCompensationClaims.jsx`: form gửi đơn *(cho phép chọn món `unverified` + thêm `claim_only`, `requestedAmount` thủ công tùy chọn)*, màn chi tiết 4 khoản tiền tách bạch, bổ sung chứng cứ, **banner/modal đồng thuận cấn trừ (`offset-consent`)**, nút rút đơn (`withdraw`).<br>• Dựng `StaffCompensationClaimsPanel.jsx`: lập biên bản hiện trường + upload chứng cứ *(KHÔNG có form định giá)*. |

> ⚠️ **2 điều TUYỆT ĐỐI KHÔNG LÀM ở Wave 4:**
> 1. **Không** tự cộng/áp trần/tính công thức tiền bồi thường (`G3-POLICY-01` chưa chốt).
> 2. **Không** sửa nội dung pháp lý Điều 6 trong `FE/src/pages/ManagerAgreementDetailPage.jsx:675-694` (`G3-LEGAL-01` chưa được PO/Pháp lý duyệt).

---

## 6. Bảng "File Nóng" Dễ Merge Conflict (Quy Ước Chủ Sở Hữu)

| File chung (`FE/src/...`) | Chủ sở hữu chính | Quy tắc tránh conflict |
| :--- | :---: | :--- |
| `constants/roles.js` | `FE-A` | Chỉ `FE-A` sửa ở Wave 1; `FE-B` dùng lại sau Sync Point #1 |
| `routes/AppRoutes.jsx` | `FE-A` | `FE-A` chốt khung Wave 1; các wave sau chỉ append dòng `<Route>` đúng nhóm |
| `hooks/useManagementShell.js` | `FE-A` | `FE-A` quản lý sidebar Admin/Ops/Manager |
| `context/ManagerFacilityContext.jsx` | `FE-A` | `FE-A` sửa duy nhất 1 lần ở Wave 1 |
| `api/managerCoreService.js` | `FE-A` | Wave 4 dùng file riêng `compensationClaimService.js`, **không** nhồi thêm vào `managerCoreService.js` |
| `pages/ManagerShifts.jsx` | `FE-A` | `FE-A` ôm cả G5 + G7 nên không bao giờ 2 người cùng sửa |
| `pages/CustomerStoragePass.jsx` | `FE-B` | `FE-B` ôm cả G4 + G6 nên không bao giờ 2 người cùng sửa |
| `pages/CustomerSupport.jsx` | `FE-B` | `FE-B` phụ trách cả G4 snapshot, G6 urgent ticket & G3 customer claim |
| `api/compensationClaimService.js` | `FE-B` | `FE-B` tạo sớm đầu Wave 4, `FE-A` import dùng chung |

---

## 7. Checklist Nghiệm Thu Cuối (Smoke Test 5 Role Trước Khi Release)

1. **`admin@gmail.com` / `1`:** Tạo user role `business_operations_manager`, gán cơ sở Staff/Manager, xem Audit Logs & Compensation Claim **chỉ đọc**; không thấy/không truy cập được Pricing, Shifts, Reports hay nút duyệt Claim.
2. **`operations@gmail.com` / `1`:** Xem Overview/Reports (+ tải CSV mở tiếng Việt chuẩn Excel), chỉnh **Transfer Limits** (`PUT /v1/operations/policies/transfer-limits` → kiểm tra bên Customer `maxTransfers` đổi ngay), chỉnh phí chuyển/vệ sinh (`facilityId: null`), xem Peak Hours toàn chuỗi (có `checkInCount`/`checkOutCount`), xếp ca đa cơ sở, duyệt cuối & ghi nhận payout Compensation Claim (kèm UNC, không tạo dòng bên `Refunds`).
3. **`manager@gmail.com` / `1`:** Chỉ thấy cơ sở Thủ Đức (`facilityId = 1`); chỉnh giá trong khung `PriceRange`, duyệt transfer 1 phía sau khi khách chấp thuận phí, duyệt đổi ca 1-1 sau khi đồng nghiệp đồng ý, xem Peak Hours cơ sở mình, nhận thông báo `[URGENT CHECK-IN]`, đánh giá thủ công Compensation Claim *(không có nút duyệt cuối)*.
4. **`staff@gmail.com` / `1`:** Check-in trực tiếp tại quầy, xác minh `stored_items` sau `Inspection completed`, gửi & nhận lời mời đổi ca 1-1, lập biên bản hiện trường Compensation Claim *(không có form định giá)*.
5. **`customer@gmail.com` / `1`:** Xem `Inventory` **không** bị bắt nhập PIN; đặt kho thấy cảnh báo ca trực (`shift-coverage`); gửi ticket check-in khẩn khi không có Staff trực *(bấm lại bị `429`)*; PIN vẫn bị khóa trước khi Staff check-in; preview/accept phí chuyển kho tách dòng; tạo Compensation Claim với món `unverified` + đồng ý/từ chối cấn trừ; nhận & đánh dấu đọc thông báo không bị mất sau F5.
