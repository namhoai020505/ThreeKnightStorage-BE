# Báo Cáo Backend & ToDo Cho Frontend: Hệ Thống Thông Báo (Notification Core — Flow 1–7)

> **Nhánh BE:** `feat/be-notification-core-and-all-flows` (commits `1b8a607`, `da6aa05`)  
> **Cập nhật:** 2026-12-05  
> **Trạng thái Backend & Database:** Hoàn thành trên BE (`347/347` tests passed ở các suite unit/integration không phụ thuộc live external sandbox; đã áp dụng migration `read_at` lên LocalDB `SelfStoragePRN222`).

---

## Phần 1: Contract API, SignalR & Danh Mục Sự Kiện Từ Backend

### 1.1. Database & Nguyên tắc Anti-Hardcode trên BE

- Bảng `[core].[notifications]` đã được bổ sung cột `read_at DATETIMEOFFSET(7) NULL` và filtered index `notifications_user_unread_idx` qua [Migration_Add_NotificationsReadAt.sql](file:///c:/Users/namho/Downloads/FPT/swp/SelfStorageSystem-BE/DB/Migration_Add_NotificationsReadAt.sql) (đồng bộ cả `CleanInstall.sql` và `Full.sql`).
- Toàn bộ cờ bật/tắt thông báo, danh sách role nhận tin, format ngày/tiền tệ (`vi-VN`, `dd/MM/yyyy`), nhãn phí và **toàn bộ 29 template** đều đọc từ `IOptions<NotificationSettings>` ([NotificationSettings.cs](file:///c:/Users/namho/Downloads/FPT/swp/SelfStorageSystem-BE/BE/SelfStorageSystem.Application/Settings/NotificationSettings.cs)) + hằng số [NotificationConstants.cs](file:///c:/Users/namho/Downloads/FPT/swp/SelfStorageSystem-BE/BE/SelfStorageSystem.Domain/Constants/NotificationConstants.cs), không hardcode trong Service/Controller.
- Kể cả khi người dùng **offline tại thời điểm sự kiện xảy ra**, toàn bộ thông báo đều được lưu vào DB `core.notifications` và có thể tải lại qua Inbox REST API (không còn bị mất sau khi F5 như khi chỉ bắn SignalR trước đây).

---

### 1.2. REST API Endpoints (`NotificationsController`)

Tất cả endpoint yêu cầu `Authorization: Bearer <accessToken>` (`[Authorize]`), trả về wrapper chuẩn `ApiResponse<T>`. FE nên dùng tiền tố `/v1/notifications` (nhất quán với `rentalApi.js` đang dùng `apiClient` có base `/api`). BE hỗ trợ đồng thời cả `/api/notifications` và `/api/v1/notifications`.

| Method | Path | Query / Param | Response (`data`) | Ghi chú |
| :--- | :--- | :--- | :--- | :--- |
| `GET` | `/v1/notifications` | `pageNumber` (mặc định `1`), `pageSize` (`20`, max `100`), `unreadOnly` (`bool?`), `templateCode` (`string?`) | `NotificationInboxPageDto` | Lọc theo `userId` từ JWT, mới nhất lên đầu (`CreatedAt DESC, Id DESC`) |
| `GET` | `/v1/notifications/unread-count` | — | `UnreadCountDto` (`{ unreadCount }`) | Đếm nhanh từ DB qua index `read_at IS NULL` |
| `PATCH` | `/v1/notifications/{id}/read` | `id` (`long`) | `NotificationItemDto` | Chỉ user sở hữu được đánh dấu; sai owner/không tồn tại -> `404` |
| `PATCH` | `/v1/notifications/read-all` | — | `MarkAllNotificationsReadResultDto` (`{ markedCount, readAt }`) | Đánh dấu đọc tất cả thông báo chưa đọc của user hiện tại |

#### Cấu trúc DTO trả về (`SelfStorageSystem.Contracts.Notifications`)

```json
// NotificationInboxPageDto
{
  "items": [
    {
      "id": 101,
      "channel": "in_app",
      "templateCode": "incoming_cross_facility_transfer_requested",
      "title": "[Khách sắp chuyển đến #15] Từ Chi nhánh HCM -> Chi nhánh Hà Nội",
      "message": "Khách hàng Nguyen Van A (HĐ AG-001) đã gửi yêu cầu chuyển từ Chi nhánh HCM sang Chi nhánh Hà Nội (Medium Cold), dự kiến nhận kho ngày 10/12/2026.",
      "payloadJson": "{...}",
      "data": {
        "transferRequestId": 15,
        "agreementId": 8,
        "agreementNo": "AG-001",
        "fromFacilityId": 1,
        "requestedFacilityId": 2,
        "moveOutDate": "2026-12-09",
        "moveInDate": "2026-12-10"
      },
      "status": "sent",
      "isRead": false,
      "readAt": null,
      "scheduledAt": "2026-12-05T03:00:00+00:00",
      "sentAt": "2026-12-05T03:00:00+00:00",
      "createdAt": "2026-12-05T03:00:00+00:00"
    }
  ],
  "totalCount": 12,
  "unreadCount": 4,
  "pageNumber": 1,
  "pageSize": 20,
  "totalPages": 1
}
```

> **Lưu ý:** Trường `message` và `data` đã được BE tự động bóc sẵn kể cả với các bản ghi cũ (legacy `{ body }` hoặc payload phẳng từ `StorageLifecycleService` / `REFUND_PAYOUT_COMPLETED`), FE chỉ cần render trực tiếp `item.title`, `item.message`, `item.isRead`, `item.createdAt` và điều hướng dựa vào `item.templateCode` + `item.data`.

---

### 1.3. SignalR Realtime Contract (`NotificationHub` -> `/hubs/notifications`)

FE đã kết nối sẵn tại `SelfstorageSystem-FE/FE/src/services/signalrService.js` và `SelfstorageSystem-FE/FE/src/context/SignalRContext.jsx`:

- **Group cá nhân (tự động join khi connect):** `user_{userId}` -> nhận sự kiện chính **`NotificationReceived`** với payload:
  ```json
  {
    "title": "...",
    "message": "...",
    "extra": { "...data object..." },
    "timestamp": "2026-12-05T03:00:00+00:00"
  }
  ```
- **Group cơ sở (Staff / Manager gọi `joinFacility(facilityId)`):** `facility_{facilityId}` -> nhận **`TransferRequestUpdated`**, **`TicketUpdated`**, **`ReservationConfirmed`**, **`UnitStatusChanged`**.
- Lưu ý: khi chuyển kho **khác cơ sở**, BE gửi **`TransferRequestUpdated`** tới **cả 2 group** `facility_{sourceFacilityId}` lẫn `facility_{requestedFacilityId}`, đồng thời lưu DB + gửi `NotificationReceived` tới từng `user_{id}` của **Facility Manager & Facility Staff** đang active tại cơ sở đích (`StaffFacilityAssignments` còn hiệu lực).

---

### 1.4. Bảng Đầy Đủ `TemplateCode` & Gợi Ý Deep-Link Cho FE (Flow 1–7)

| Flow | `templateCode` | Người nhận | Các trường chính trong `item.data` | Route gợi ý khi click |
| :--- | :--- | :--- | :--- | :--- |
| **Flow 1** | `payment_confirmed` | Customer | `reservationId`, `paymentId`, `facilityId` | `/reservations/${data.reservationId}` hoặc `/billing` |
| **Flow 1** | `facility_reservation_paid` | Manager, Staff | `reservationId`, `paymentId`, `facilityId` | Staff `/staff`, Manager `/manager-units` |
| **Flow 1** | `payment_partial_received` | Customer | `paymentId`, `invoiceId` | `/billing` |
| **Flow 1** | `payment_late_reconciliation` | Customer | `paymentId`, `reservationId`, `requiresReconciliation` | `/billing` hoặc `/support` |
| **Flow 2** | `check_in_completed` | Customer | `agreementId`, `unitId`, `unitCode` | `/my-units` |
| **Flow 3/5** | `incoming_cross_facility_transfer_requested` | Manager & Staff cơ sở **đích** | `transferRequestId`, `agreementId`, `fromFacilityId`, `requestedFacilityId`, `moveInDate` | Manager `/manager-transfers` (hoặc `/manager-units`), Staff `/staff` |
| **Flow 3/5** | `outgoing_transfer_approval_needed` | Manager cơ sở **nguồn** | `transferRequestId`, `agreementId`, `fromFacilityId`, `requestedFacilityId` | `/manager-transfers` |
| **Flow 3/5** | `transfer_fees_accepted_source` | Manager cơ sở **nguồn** | `transferRequestId`, `agreementId`, `totalAmount` | `/manager-transfers` |
| **Flow 3/5** | `incoming_cross_facility_transfer_approved` | Manager & Staff cơ sở **đích** | `transferRequestId`, `toUnitId`, `toUnitCode`, `moveInDate` | Manager `/manager-transfers`, Staff `/staff` |
| **Flow 3/5** | `incoming_cross_facility_transfer_rejected` | Manager & Staff cơ sở **đích** | `transferRequestId`, `reason` | Manager `/manager-transfers`, Staff `/staff` |
| **Flow 3/5** | `incoming_cross_facility_transfer_cancelled` | Manager & Staff cơ sở **đích** | `transferRequestId`, `requestedFacilityId`, `status` | Manager `/manager-transfers`, Staff `/staff` |
| **Flow 3/5** | `incoming_cross_facility_transfer_completed` | Manager & Staff cơ sở **đích** | `transferRequestId`, `toUnitId`, `toUnitCode`, `moveInDate` | Manager `/manager-transfers`, Staff `/staff` |
| **Flow 3/5** | `transfer_approved_customer` | Customer | `transferRequestId`, `agreementId`, `invoiceId`, `paymentStatus`, `toUnitCode` | `/my-units` (mở modal thanh toán/chi tiết chuyển kho) |
| **Flow 3/5** | `transfer_rejected_customer` | Customer | `transferRequestId`, `agreementId`, `reason` | `/my-units` |
| **Flow 3/5** | `transfer_expired_customer` | Customer | `transferRequestId`, `agreementId` | `/my-units` |
| **Flow 4** | `price_rate_updated` | Customer *(tắt mặc định từ 2026-12-09)* | `facilityId`, `unitTypeId`, `monthlyRate`, `validFrom`, `validTo` | `/home` (chỉ bật nếu config `NotifyCustomersOnRateChange = true`; nội bộ dùng `price_rate_updated_internal`) |
| **Flow 4** | `fee_rule_updated` | Customer *(tắt mặc định từ 2026-12-09)* | `feeRuleId`, `feeType`, `facilityId`, `unitTypeId`, `validFrom`, `validTo` , `reason` | `/home` hoặc `/my-units` (chỉ bật nếu config `NotifyCustomersOnFeeRuleChange = true`; nội bộ dùng `fee_rule_updated_internal`) |
| **Flow 4** | `promotion_launched` | Customer *(tắt mặc định từ 2026-12-09)* | `promotionId`, `promoCode`, `discountType`, `discountValue`, `validFrom`, `validTo` | `/home` (chỉ bật nếu config `NotifyCustomersOnPromotionLaunched = true`; nội bộ dùng `promotion_launched_internal`) |
| **Flow 4** | `policy_version_published_customer` | Customer *(opt-in thủ công)* | `policyId`, `policyType`, `version`, `validFrom`, `validTo` | Chỉ gửi khi Operations chủ động chọn `notifyCustomers = true` (mặc định `false`); nội bộ luôn nhận `policy_version_published_internal` |
| **Flow 5/6** | `move_out_requested_facility` | Manager, Staff | `moveOutRequestId`, `agreementId`, `facilityId`, `requestedMoveOutDate` | Manager `/manager-moveouts` (hoặc `/manager-agreements/${id}`), Staff `/staff` |
| **Flow 5/6** | `move_out_inspection_assigned_staff` | Facility Staff | `inspectionId`, `agreementId`, `storageUnitId` | `/staff` (tab Move-Out / Inspections) |
| **Flow 5/6** | `move_out_inspection_completed` | Customer | `moveOutId`, `agreementId`, `refundId`, `refundAmount`, `penaltyInvoiceId` | `/my-units` hoặc `/billing` |
| **Flow 5/6** | `penalty_invoice_created` | Customer | `agreementId`, `invoiceId`, `extraPenalty` | `/billing` |
| **Flow 6** | `rental_renewal_completed` | Customer | `agreementId`, `renewalId`, `newEndDate` | `/my-units` |
| **Flow 6** | `access_locked_overdue` | Customer | `agreementId`, `lockedAt` | `/access-control` hoặc `/billing` |
| **Flow 6** | `unit_reassigned_customer` | Customer | `agreementId`, `oldUnitId`, `newUnitId`, `newUnitCode` | `/my-units` hoặc `/access-control` |
| **Flow 6** | `refund_decided_customer` | Customer | `refundId`, `decision`, `approvedAmount`, `agreementId` | `/billing` hoặc `/my-units` |
| **Flow 6** | `REFUND_PAYOUT_COMPLETED` | Customer | `refundId`, `agreementId`, `amount`, `transactionReference` | `/billing` |
| **Flow 6** | `rental_expiry_*` / `rental_overdue_*` *(legacy)* | Customer / Manager | `agreementId` | Customer `/my-units`, Manager `/manager-delinquency` |
| **Flow 7** | `support_ticket_created_facility` | Manager, Staff | `ticketId`, `ticketNo`, `facilityId`, `category`, `priority` | Manager `/manager-tickets`, Staff `/staff` |
| **Flow 7** | `support_ticket_assigned_staff` | Facility Staff | `ticketId`, `ticketNo`, `facilityId` | `/staff` (tab Tickets) |
| **Flow 7** | `ticket_charge_invoice` | Customer | `ticketId`, `invoiceId`, `invoiceNo`, `amount` | `/billing` |
| **Flow 7** | `support_ticket_resolved_customer` | Customer | `ticketId`, `ticketNo`, `status` | `/support` |

---

## Phần 2: Danh Sách ToDo Cho Frontend (`SelfstorageSystem-FE`)

### Checklist tổng quan

- [ ] **FE-NOTIF-01:** Tạo constants & route mapper (không hardcode URL/nhãn/màu rải rác trong JSX)
- [ ] **FE-NOTIF-02:** Tạo `notificationApi.js` gọi 4 endpoints BE
- [ ] **FE-NOTIF-03:** Tạo `NotificationContext.jsx` (hoặc mở rộng `SignalRContext.jsx`) quản lý `unreadCount` + danh sách Inbox đồng bộ realtime
- [ ] **FE-NOTIF-04:** Tạo component `<NotificationBell />` (dropdown + badge đỏ + đánh dấu đã đọc)
- [ ] **FE-NOTIF-05:** Gắn `<NotificationBell />` vào `Header.jsx` (Customer + Staff) và `AdminTopbar.jsx` (Manager + Admin/Operations)
- [ ] **FE-NOTIF-06:** Tạo trang Inbox đầy đủ `/notifications` (lọc chưa đọc / theo nhóm / phân trang / mark all read)
- [ ] **FE-NOTIF-07:** Auto-refresh UI & Highlight thông báo hiệu lực giá/chuyển cơ sở trên các màn hình nghiệp vụ liên quan
- [ ] **FE-NOTIF-08:** Kiểm thử đa vai trò, Dark/Light theme & Đa ngôn ngữ (`vi` / `en`)

---

### Chi tiết từng đầu việc

#### 1. Tạo `FE/src/constants/notificationConstants.js` *(FE-NOTIF-01)*
- Khai báo tập trung:
  - `NOTIFICATION_ENDPOINTS`:
    - `LIST: "/v1/notifications"`
    - `UNREAD_COUNT: "/v1/notifications/unread-count"`
    - `MARK_READ: (id) => \`/v1/notifications/${id}/read\``
    - `MARK_ALL_READ: "/v1/notifications/read-all"`
  - `NOTIFICATION_PAGINATION = { DEFAULT_PAGE: 1, DEFAULT_PAGE_SIZE: 20, BELL_PREVIEW_SIZE: 8 }`
  - `NOTIFICATION_TEMPLATE_GROUPS`: gom nhóm theo category (`pricing`, `transfer`, `payment`, `support`, `operations`, `overdue`) để hiển thị icon (`payments`, `swap_horiz`, `sell`, `support_agent`, `warning`, `warehouse`), màu badge (`emerald`, `amber`, `rose`, `blue`, `indigo`), và hàm `resolveNotificationTarget(item, userRoles)` ánh xạ theo bảng 1.4.

#### 2. Tạo `FE/src/services/api/notificationApi.js` *(FE-NOTIF-02)*
- Dùng đúng helper `apiClient`, `unwrap`, `unwrapRequired` của dự án (như `rentalApi.js`):
  ```js
  getNotifications({ pageNumber = 1, pageSize = 20, unreadOnly, templateCode } = {})
  getUnreadCount()
  markAsRead(id)
  markAllAsRead()
  ```
- Xử lý an toàn fallback nếu BE trả mảng rỗng hoặc network timeout.

#### 3. Tạo `FE/src/context/NotificationContext.jsx` & tích hợp `SignalRContext.jsx` *(FE-NOTIF-03)*
- Hiện tại `SignalRContext.jsx` chỉ lưu `liveToast` 5 giây rồi mất. Cần:
  1. Bọc `NotificationProvider` bên trong `SignalRProvider` (ở `App.jsx` hoặc gốc provider tree sau `AuthProvider`).
  2. Khi `user` thay đổi (đăng nhập):
     - Gọi song song `notificationApi.getUnreadCount()` và `notificationApi.getNotifications({ pageNumber: 1, pageSize: 20 })`.
  3. Khi nhận event **`NotificationReceived`** từ `subscribe("NotificationReceived", ...)`:
     - Tăng `unreadCount` tạm thời (`prev + 1`) hoặc gọi ngay `refreshInbox()` để đồng bộ `id` thật từ DB (nên gọi `refreshInbox()` để lấy `id` DB thật giúp user click mark-as-read ngay lập tức mà không bị thiếu `id`).
  4. Khi `markAsRead(id)` được gọi:
     - Optimistic update: đánh dấu `isRead = true` ở state cục bộ và giảm `unreadCount = Math.max(0, prev - 1)`, gọi `PATCH /v1/notifications/{id}/read`, rollback nếu lỗi.
  5. Khi `markAllAsRead()` được gọi:
     - Gọi `PATCH /v1/notifications/read-all`, cập nhật toàn bộ `items` -> `isRead = true`, `unreadCount = 0`.
  6. **Lưu ý `Header.jsx` lines 30–42 hiện tại:** Hiện `Header.jsx` đang gọi `refreshUser?.()` mỗi khi nhận `NotificationReceived`. Hãy giữ lại toast hoặc tách rõ: `SignalRContext` giữ `liveToast`, còn `NotificationContext` quản lý badge & danh sách để tránh re-fetch `/auth/me` thừa nếu không cần thiết (chỉ `refreshUser()` khi thông báo liên quan đổi role/profile).

#### 4. Tạo component `<NotificationBell />` tại `FE/src/components/NotificationBell.jsx` *(FE-NOTIF-04)*
- UI/UX cần có:
  - Nút chuông tròn/bo góc đồng bộ chiều cao với `ThemeSwitcher` / `LanguageSwitcher` ở cả `Header.jsx` và `AdminTopbar.jsx`.
  - Badge số lượng chưa đọc (`unreadCount > 0`, hiển thị `99+` nếu `> 99`).
  - Popover/Dropdown (đóng khi click ra ngoài hoặc nhấn `Escape` — tham khảo logic `dropdownRef` trong `AdminTopbar.jsx`):
    - Header: `"Thông báo"` + badge số chưa đọc + nút `"Đánh dấu đã đọc tất cả"` (disable khi `unreadCount === 0`).
    - Body (max-height scroll ~380px): hiển thị tối đa `8` item gần nhất.
      - Item chưa đọc: nền nhạt nổi bật + chấm xanh/đỏ nhỏ bên trái.
      - Hiển thị: Icon theo loại + `title` (bold) + `message` (2 dòng truncate) + thời gian tương đối (`"2 phút trước"`, `"Hôm qua"` qua `dayjs` hoặc `Intl.RelativeTimeFormat`).
      - Highlight đặc biệt cho `price_rate_updated` / `fee_rule_updated` (tag ngày áp dụng lấy từ `item.data.validFrom` nếu có) và `incoming_cross_facility_transfer_*` (tag cơ sở nguồn -> đích).
    - Footer: link `"Xem tất cả thông báo"` -> điều hướng tới `/notifications`.
  - Hành động khi click vào 1 item:
    - Nếu `!item.isRead` -> gọi `markAsRead(item.id)`.
    - Đóng dropdown và `navigate(resolveNotificationTarget(item, user?.roles))`.

#### 5. Gắn `<NotificationBell />` vào 2 Topbar dùng chung *(FE-NOTIF-05)*
- [ ] **`FE/src/components/Header.jsx`** (line ~114, ngay trước khối menu avatar `{user ? (...)}`): chỉ render `{user && <NotificationBell />}` — lập tức phủ toàn bộ trang **Customer** (`CustomerHome`, `CustomerMyUnits`, `CustomerBilling`, `CustomerSupport`, `CustomerAccessControl`, `Profile`) và **`StaffDashboard`**.
- [ ] **`FE/src/components/AdminTopbar.jsx`** (bên cạnh `ThemeSwitcher` / `LanguageSwitcher`): render `<NotificationBell />` — lập tức phủ toàn bộ trang **Facility Manager**, **Business Operations Manager**, và **System Admin** thông qua `AdminLayouts.jsx`.

#### 6. Tạo trang Inbox đầy đủ `/notifications` (`FE/src/pages/NotificationsPage.jsx`) *(FE-NOTIF-06)*
- Đăng ký route `/notifications` trong `App.jsx` (yêu cầu đăng nhập, giữ shell tương ứng nếu employee hay customer, hoặc dùng `Header` / `AdminLayouts` theo role).
- Tính năng:
  - Tab lọc: `Tất cả` | `Chưa đọc (unreadCount)` | Lọc nhanh theo nhóm (`Biểu giá & Ưu đãi`, `Chuyển cơ sở`, `Thanh toán & Hợp đồng`, `Hỗ trợ & Sự cố`).
  - Phân trang (`pageNumber`, `totalPages` từ BE) hoặc nút `"Tải thêm"`.
  - Hiển thị đầy đủ nội dung `message` không bị cắt dòng (để Customer đọc đủ bảng giá mới + ngày hiệu lực, và Staff/Manager cơ sở đến đọc đủ mã HĐ + tên khách + ngày nhận kho dự kiến).
  - Nút `"Đánh dấu đã đọc"` từng dòng và `"Đánh dấu đã đọc tất cả"`.

#### 7. Kết nối Auto-Refresh UI tại các màn hình nghiệp vụ liên quan *(FE-NOTIF-07)*
- **Màn hình Chuyển kho của Manager & Staff (`Manager` & `StaffDashboard`):**
  - Đảm bảo `joinFacility(selectedFacilityId)` luôn được gọi mỗi khi Manager hoặc Staff chọn/đổi cơ sở (kiểm tra `ManagerTransfer` / `StaffDashboard.jsx` đã gọi `joinFacility`, đảm bảo Manager cũng gọi khi đang xem tab chuyển kho).
  - Khi nhận SignalR `TransferRequestUpdated` hoặc `NotificationReceived` với `templateCode` bắt đầu bằng `incoming_cross_facility_transfer_*`: tự động reload danh sách yêu cầu chuyển kho đến/đi mà không cần F5.
  - Ở danh sách chuyển kho tại cơ sở đến, hiển thị rõ **cơ sở nguồn -> cơ sở đích**, **loại kho yêu cầu**, **ô kho đã gán (`targetUnitCode`)**, và **ngày dự kiến nhận kho (`moveInDate`)** để Staff/Manager chuẩn bị kho.
- **Màn hình Customer (`CustomerHome`, `CustomerStorageDetail`, `CustomerMyUnits`, `CustomerBilling`):**
  - Khi nhận SignalR `NotificationReceived` với `price_rate_updated`, `fee_rule_updated`, `promotion_launched` -> hiển thị thông báo nổi rõ **ngày bắt đầu áp dụng (`validFrom`)** và refresh báo giá / biểu giá nếu Customer đang mở trang đặt kho.
  - Khi nhận `payment_confirmed` / `ticket_charge_invoice` / `transfer_approved_customer` / `unit_reassigned_customer` -> auto-refresh dữ liệu đơn hàng / hóa đơn / ô kho tương ứng.

#### 8. Bộ Key i18n cần bổ sung (VIE / ENG) & Kiểm thử nghiệm thu *(FE-NOTIF-08)*
- Bổ sung key dịch cho `notifications.title`, `notifications.unread`, `notifications.mark_all_read`, `notifications.empty`, `notifications.view_all`, `notifications.filter_all`, `notifications.filter_unread`, `notifications.effective_from`... vào `LanguageContext` (hỗ trợ cả tiếng Việt & tiếng Anh, tương thích Dark/Light mode của Tailwind `dark:*`).
- **Kịch bản QA bắt buộc trên FE trước khi merge:**
  1. **Customer offline lúc Admin đổi giá / thêm phí mới (`ValidFrom` tương lai):** Customer login lại sau đó -> Badge chuông phải hiển thị `1`, mở ra thấy đúng tiêu đề + ngày hiệu lực `dd/MM/yyyy`, click vào mất chấm chưa đọc và nhảy đúng trang `/home`.
  2. **Chuyển kho liên cơ sở (HCM -> Hà Nội):** Customer tạo yêu cầu chuyển từ HCM sang Hà Nội -> **Cả Manager lẫn Staff đang online ở Hà Nội** bật toast + tăng badge chuông ngay lập tức mà **Staff ở Đà Nẵng / nhân viên đã hết hạn phân công không nhận**; khi Manager HCM duyệt gán ô và khi PayOS webhook hoàn tất thanh toán -> Staff/Manager Hà Nội nhận tiếp thông báo cập nhật kèm mã ô kho.
  3. **Support Ticket & Move-out & Hoàn tiền:** Customer tạo Ticket / gửi yêu cầu trả kho -> Staff/Manager cơ sở nhận chuông; Manager phân công/đóng Ticket/duyệt hoàn tiền -> Customer nhận chuông.
  4. **Đánh dấu đã đọc tất cả & phân trang:** Click `"Đánh dấu đã đọc tất cả"` -> `unreadCount` về `0` trên toàn bộ UI ngay lập tức, F5 trang giữ nguyên `0`.
