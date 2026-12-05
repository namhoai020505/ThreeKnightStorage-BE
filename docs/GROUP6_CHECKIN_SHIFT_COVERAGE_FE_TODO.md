# Group 6 — Check-in Khi Không Có Staff Trực: Lịch Trực & Hỗ Trợ Khẩn (FE ToDo)

Tài liệu bàn giao API BE và danh sách công việc chi tiết cho FE theo **Nhóm 6 (`AC-6.1` – `AC-6.3`)** — phương án **6A** (giữ nguyên check-in trực tiếp tại quầy có Staff/Manager, **không** self-check-in, **không** remote check-in cho Manager, **không** cấp PIN trước khi check-in).

> **DB Migration:** **Không cần migration DB mới** (tái sử dụng 100% `core.staff_shifts`, `core.shift_assignments`, `core.support_tickets`, `core.notifications`).

---

## 1. Luồng 3 bước đã hoạt động đầy đủ ở BE

1. **Bước 1 — Cảnh báo sớm lịch trực (`AC-6.1`):**
   - Tách bạch rõ 2 cờ trên `FacilityShiftCoverageDto`:
     - `hasAssignedShiftOnDate`: cơ sở có ca trực (không `cancelled`) với `>= 1` nhân sự được phân công (không `absent`) trong ngày `date` theo `Facility.Timezone`.
     - `hasActiveStaffOnShiftNow`: tại đúng thời điểm truy vấn có `>= 1` nhân sự **đã thực sự điểm danh vào ca** (`status = 'checked_in'`, `check_in_at != null`, `check_out_at == null`) trong ca đang diễn ra (`starts_at <= now < ends_at`).
2. **Bước 2 — Gửi yêu cầu hỗ trợ check-in khẩn (`AC-6.3`):**
   - Khi `hasActiveStaffOnShiftNow === false`, Customer gọi `POST /api/customer/support-tickets/urgent-check-in` kèm `agreementId` hoặc `reservationId` của chính mình (BE tự suy ra `facilityId`, không nhận từ body để tránh spoof).
   - BE tạo `SupportTicket` với `priority = "urgent"`, `category = "access"`, `status = "pending_manager_review"`, subject prefix `[URGENT CHECK-IN]`, và bắn notification `urgent_check_in_assistance_facility` tới toàn bộ `facility_manager` + `facility_staff` đúng cơ sở.
   - Chống spam 3 lớp (`429 Too Many Requests`, cấu hình trong `RentalSettings`): chặn trùng ticket khẩn đang mở, cooldown `CheckInEscalationCooldownMinutes` (mặc định `15` phút), và trần 24h `CheckInEscalationMaxPerDay` (mặc định `5` lần).
3. **Bước 3 — Bàn giao trực tiếp tại quầy & khóa PIN an toàn (`AC-6.2`):**
   - Manager/Staff nhận thông báo & ticket khẩn để điều phối nhân sự trực tiếp tại quầy thực hiện quy trình check-in chuẩn (`/api/v1/staff/check-ins/verify-qr` + `/confirm`).
   - Trước khi hoàn tất check-in (`CheckedInAt == null`), `GET .../access-credentials` vẫn chặn cấp PIN (`RentalErrors.AgreementNotCheckedIn`), kể cả sau khi khách đã gửi ticket khẩn.

---

## 2. Hợp đồng API & Payload

### 2.1. `FacilityShiftCoverageDto`
```json
{
  "facilityId": 1,
  "facilityName": "Thu Duc Hub",
  "facilityTimezone": "Asia/Ho_Chi_Minh",
  "date": "2026-12-05",
  "evaluatedAt": "2026-12-05T00:00:00Z",
  "hasAssignedShiftOnDate": true,
  "assignedShiftCountOnDate": 2,
  "assignedStaffCountOnDate": 2,
  "hasActiveStaffOnShiftNow": false,
  "activeStaffOnShiftNowCount": 0,
  "warningCode": "CheckIn.NoActiveStaffOnShiftNow",
  "warningMessage": "Cơ sở đã có lịch phân công ca trực nhưng hiện tại chưa có nhân viên điểm danh đang trực tại quầy. Bạn có thể gửi yêu cầu hỗ trợ check-in khẩn.",
  "shiftsOnDate": [
    {
      "shiftId": 10,
      "shiftName": "Ca Sáng",
      "startsAt": "2026-12-05T00:00:00Z",
      "endsAt": "2026-12-05T05:00:00Z",
      "shiftStatus": "open",
      "assignedStaffCount": 1,
      "activeCheckedInStaffCount": 0
    }
  ]
}
```
- Các giá trị `warningCode`:
  - `null`: ngày chọn đã có ca phân công (và nếu là hôm nay thì hiện đang có Staff trực).
  - `"CheckIn.NoAssignedShiftOnDate"`: ngày chọn chưa có ca trực nào có nhân sự phân công (hoặc ca trống/vắng/hủy).
  - `"CheckIn.NoActiveStaffOnShiftNow"`: hôm nay đã có ca phân công nhưng tại thời điểm hiện tại chưa có Staff điểm danh đang trực (`checked_in`).

### 2.2. Các endpoint trả lịch trực
1. **Tra cứu độc lập (public / `AllowAnonymous`):**
   - `GET /api/v1/facilities/{facilityId}/shift-coverage?date=YYYY-MM-DD`
   - (Alias) `GET /api/customer/facilities/{id}/shift-coverage?date=YYYY-MM-DD`
   - Nếu bỏ trống `date`, BE tự lấy ngày hiện tại theo `Facility.Timezone`.
2. **Tích hợp sẵn (field optional `startDateShiftCoverage`, backward-compatible):**
   - `POST /api/v1/pricing/quote` → `PricingQuoteDto.startDateShiftCoverage`
   - `POST /api/customer/reservations` & `POST /api/v1/reservations` → `CreateReservationResponse.startDateShiftCoverage`
   - `GET /api/customer/reservations/{id}` & `GET /api/v1/reservations/{reservationId}` → `ReservationDetailDto.startDateShiftCoverage`

### 2.3. Endpoint gửi yêu cầu hỗ trợ check-in khẩn
- `POST /api/customer/support-tickets/urgent-check-in`
- **Role:** `storage_customer`
- **Body (`CreateUrgentCheckInAssistanceRequest`):** *(bắt buộc truyền ít nhất `agreementId` hoặc `reservationId`)*
```json
{
  "agreementId": 500,
  "reservationId": 400,
  "note": "Tôi đang chờ trước cổng kho cần nhận phòng F1-S01",
  "contactPhone": "0909123456"
}
```
- **Response (`201 Created` — `ApiResponse<UrgentCheckInAssistanceResponseDto>`):**
```json
{
  "ticket": {
    "id": 91,
    "ticketNo": "TCK-20261205-XY12AB",
    "facilityId": 1,
    "facilityName": "FAC-1",
    "category": "access",
    "priority": "urgent",
    "subject": "[URGENT CHECK-IN] Hỗ trợ nhận kho AGR-G6-500",
    "status": "pending_manager_review",
    "displayStatus": "pending_manager_review",
    "createdAt": "2026-12-05T00:05:00Z"
  },
  "facilityId": 1,
  "facilityName": "Thu Duc Hub",
  "agreementId": 500,
  "reservationId": 400,
  "hasActiveStaffOnShiftNow": false,
  "hasAssignedShiftToday": true,
  "cooldownMinutes": 15,
  "nextAllowedAt": "2026-12-05T00:20:00Z"
}
```

### 2.4. Bảng mã lỗi cần xử lý trên UI
| Mã lỗi (`error.code`) | HTTP | Gợi ý hiển thị UI |
| --- | --- | --- |
| `Ticket.StaffCurrentlyOnShift` | 409 | Hiện đang có nhân viên trực tại quầy của cơ sở. Vui lòng tới trực tiếp quầy để làm thủ tục nhận kho. |
| `Ticket.AlreadyCheckedIn` | 409 | Đặt chỗ / hợp đồng này đã hoàn tất check-in. |
| `Ticket.CheckInNotEligible` | 409 | Đặt chỗ / hợp đồng chưa thanh toán xác nhận hoặc đã hủy/kết thúc, không thể yêu cầu hỗ trợ check-in. |
| `Ticket.UrgentCheckInAlreadyOpen` | 429 | Bạn đã có yêu cầu hỗ trợ check-in khẩn đang chờ xử lý cho đơn này. Vui lòng chờ nhân viên/quản lý phản hồi. |
| `Ticket.UrgentCheckInCooldownActive` | 429 | Hiển thị trực tiếp `error.message` (tự khớp số phút cooldown cấu hình) hoặc đếm ngược tới `nextAllowedAt`. |
| `Ticket.UrgentCheckInDailyLimitReached` | 429 | Hiển thị trực tiếp `error.message` (đã đạt giới hạn yêu cầu khẩn trong 24 giờ). |
| `Ticket.AgreementNotFound` / `ReservationNotFound` | 404 | Không tìm thấy hợp đồng/đặt chỗ thuộc tài khoản của bạn. |

---

## 3. Checklist FE ToDo chi tiết

### A. Tầng API Client
- [ ] **`FE/src/services/api/catalogApi.js`**:
  - Thêm `getFacilityShiftCoverage(facilityId, date)` gọi `GET /v1/facilities/${facilityId}/shift-coverage` với query `{ date }`.
- [ ] **`FE/src/api/customerSupportService.js`**:
  - Thêm `requestUrgentCheckInAssistance(payload)` gọi `POST /api/customer/support-tickets/urgent-check-in`.

### B. Flow chọn ngày đặt kho / báo giá (`usePaymentCheckout.js`, `CustomerPaymentCheckout.jsx`, trang đặt kho)
- [ ] Khi khách chọn `facilityId` & `startDate`, đọc `quote.startDateShiftCoverage` (hoặc gọi `getFacilityShiftCoverage(facilityId, startDate)`):
  - Nếu `hasAssignedShiftOnDate === false`: hiển thị banner cảnh báo màu vàng (*ưu tiên dịch i18n theo `warningCode = "CheckIn.NoAssignedShiftOnDate"`, fallback `warningMessage`*): **vẫn cho phép đặt**, nhưng nhắc khách cơ sở chưa có ca trực phân công vào ngày dự kiến nhận kho.
  - Nếu `hasAssignedShiftOnDate === true`: hiển thị danh sách khung giờ trực dự kiến (`shiftsOnDate`: `shiftName`, `startsAt – endsAt`, `assignedStaffCount` nhân viên) để khách chủ động giờ đến.

### C. Màn hình Chi tiết Đặt chỗ & Vé nhận kho (`CustomerReservationDetail.jsx`, `CustomerAccessControl.jsx`, `CustomerStoragePass.jsx`)
- [ ] **Hiển thị trạng thái trực thực tế (tách biệt 2 trạng thái):**
  - Badge **Lịch trực ngày nhận kho**: *Đã phân công X ca* vs *Chưa có ca phân công*.
  - Badge **Hiện tại tại quầy**: xanh *"Đang có X nhân viên trực"* (`hasActiveStaffOnShiftNow === true`) vs cam *"Chưa có nhân viên điểm danh trực lúc này"* (`hasActiveStaffOnShiftNow === false`).
- [ ] **Nút "Yêu cầu hỗ trợ check-in khẩn":**
  - Chỉ hiển thị/enable khi đơn đã `confirmed` (hoặc hợp đồng chưa `checkedInAt`) **VÀ** `hasActiveStaffOnShiftNow === false`.
  - Mở modal nhập `contactPhone` (tùy chọn) và `note` (tùy chọn), gọi `requestUrgentCheckInAssistance({ reservationId, agreementId, note, contactPhone })`.
  - Khi gửi thành công (`201`): hiển thị mã ticket (`ticket.ticketNo`), lưu `nextAllowedAt` để hiển thị trạng thái chờ cooldown và link nhanh sang chi tiết ticket (`CustomerSupport.jsx`).
  - Xử lý rõ mã `429` (cooldown / đang có ticket mở / vượt quota 24h) và `409` (`StaffCurrentlyOnShift`).
- [ ] **Tuyệt đối KHÔNG thêm nút "Tự check-in" hay mở PIN trước check-in:**
  - Giữ thông báo rõ cho khách: *"Mã PIN mở cửa chỉ được cấp sau khi nhân viên cơ sở hoàn tất đối chiếu CCCD và bàn giao trực tiếp tại quầy."*

### D. Màn hình Manager & Staff (Notification + Ticket Queue)
- [ ] Trong chuông thông báo (`Notifications`) & danh sách Ticket của Manager/Staff:
  - Làm nổi bật các ticket có `priority === "urgent"` hoặc subject bắt đầu bằng `[URGENT CHECK-IN]` (badge đỏ **KHẨN • CHECK-IN**).
  - **Không** thêm nút "Check-in từ xa" trên màn Manager — giữ đúng hướng dẫn điều phối nhân sự ra quầy xử lý check-in trực tiếp.

---

## 4. Checklist kiểm thử nhanh FE sau khi nối API
1. Chọn ngày chưa xếp ca trực → quote & `shift-coverage` hiện `warningCode = CheckIn.NoAssignedShiftOnDate` + banner cảnh báo.
2. Chọn ngày hôm nay có ca `scheduled` nhưng Staff chưa bấm `check-in` ca → hiện *"Đã có lịch trực"* nhưng *"Chưa có Staff đang trực"* (`hasActiveStaffOnShiftNow = false`) và bật nút gửi hỗ trợ check-in khẩn.
3. Khách bấm gửi hỗ trợ check-in khẩn → tạo ticket `urgent`, Manager & Staff cơ sở nhận thông báo; bấm gửi lại ngay lập tức → hiện cảnh báo `429` (chống spam).
4. Trước khi Staff check-in cho khách, màn Access Credentials vẫn báo chưa check-in, không hiển thị PIN.
5. Sau khi Staff điểm danh vào ca (`checked_in`) → badge chuyển xanh *"Đang có nhân viên trực"*, ẩn nút escalation (nếu gọi API trực tiếp trả `409 StaffCurrentlyOnShift`).
