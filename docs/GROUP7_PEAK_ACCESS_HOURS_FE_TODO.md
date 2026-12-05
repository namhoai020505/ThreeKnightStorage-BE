# Group 7 — Giờ Cao Điểm & Phân Ca (FE ToDo)

Tài liệu bàn giao API BE và danh sách công việc chi tiết cho FE theo **Nhóm 7 (Peak Access Hours Analytics & Shared Shift Scheduling)**.

> **Nhánh BE:** `feat/be-peak-access-hours-and-shift-scheduling`  
> **DB Migration:** **Không cần migration DB mới** (tái sử dụng `core.access_events`, `core.access_points`, `core.facilities`, `core.rental_agreements`, `core.inspections`, `core.staff_shifts`, `core.shift_assignments`, `core.staff_facility_assignments`).  
> **Liên quan:** Xem thêm [BUSINESS_OPERATIONS_MANAGER_AND_RBAC_FE_TODO.md](./BUSINESS_OPERATIONS_MANAGER_AND_RBAC_FE_TODO.md) để đồng bộ menu & role `business_operations_manager` trên FE.  
> **Cập nhật RBAC quan trọng:** 7 API phân ca & tra cứu nhân sự trước đây chỉ cho `FacilityManager` đã được chuyển sang `OperationsController` với dual-route (`/api/operations/...` và `/api/manager/...`), cho phép cả **`business_operations_manager`** (toàn hệ thống) và **`facility_manager`** (đúng cơ sở được gán).

---

## 1. Luồng hoạt động & Ma trận phân quyền

### 1.1. Tóm tắt luồng BE
1. Người dùng chọn **cơ sở** *(hoặc toàn hệ thống nếu là Operations Manager)*, **khoảng thời gian** *(mặc định 30 ngày gần nhất, cấu hình qua `OperationsAnalyticsSettings:DefaultLookbackDays` / `MaxLookbackDays = 366`)*, và **bộ lọc kết quả** *(mặc định `granted_and_denied`, loại `error` — chỉ áp dụng cho `access_events`)*.
2. BE xác thực JWT role + phạm vi cơ sở từ `core.staff_facility_assignments` (`EndsAt == null || EndsAt > now`).
3. BE đọc `core.access_events` trong `[from, to]`, **quy đổi `occurred_at` sang `Facility.Timezone`** (fallback `Asia/Ho_Chi_Minh` nếu timezone không hợp lệ/trống, **không** group trực tiếp theo giờ UTC) rồi gom vào **6 slot 4 giờ** nửa mở `[startHour, endHour)`:
   - Slot `0`: `00:00-04:00` (`00:00:00` → `03:59:59.999...`)
   - Slot `1`: `04:00-08:00` (`04:00:00` thuộc slot này)
   - Slot `2`: `08:00-12:00`
   - Slot `3`: `12:00-16:00`
   - Slot `4`: `16:00-20:00`
   - Slot `5`: `20:00-24:00` (`23:59:59.999...` thuộc slot này)
4. Song song đó, BE tổng hợp **tải phục vụ trực tiếp tại quầy (cần Staff)** vào đúng 6 slot 4 giờ theo `Facility.Timezone` *(không bị ảnh hưởng bởi bộ lọc `result` của `access_events`)*:
   - **`checkInCount`:** đếm `core.rental_agreements.checked_in_at` trong `[from, to]` (lượt bàn giao nhận kho lần đầu).
   - **`checkOutCount`:** đếm `core.inspections` loại `check_out` / `move_out` đã `completed` theo `COALESCE(inspected_at, created_at)` trong `[from, to]`, cộng thêm `core.rental_agreements.checked_out_at` **chỉ khi** hợp đồng đó chưa có biên bản `check_out`/`move_out` `completed` (tránh bỏ sót lẫn đếm trùng giữa flow V1 và legacy).
5. BE tính giao khoảng thời gian thực tế giữa các ca trực (`core.staff_shifts`, loại trừ `status = 'cancelled'`) và từng slot 4 giờ địa phương (xử lý an toàn **ca qua đêm** và **DST gap/overlap** bằng `TimeZoneHelper.LocalToUtcSafe`), đếm nhân sự từ `core.shift_assignments` thực tế (loại trừ `status = 'absent'`), **không suy đoán**.
6. Dựa trên kết quả, `business_operations_manager` hoặc `facility_manager` điều chỉnh trực tiếp lịch trực bằng **7 API phân ca có sẵn**.

### 1.2. Ma trận quyền truy cập (RBAC 5 role)

| Role (`code`) | `GET .../analytics/peak-access-hours` | 7 API phân ca & danh sách nhân sự |
| :--- | :--- | :--- |
| `business_operations_manager` | **Toàn hệ thống** (bỏ trống `facilityId`) hoặc 1 cơ sở bất kỳ | **Toàn hệ thống** (mọi `facilityId`) |
| `facility_manager` | **Chỉ cơ sở đang được gán** (bỏ trống `facilityId` → tự gộp các cơ sở mình quản lý; chọn cơ sở khác → `403`) | **Chỉ cơ sở đang được gán** (cơ sở khác → `403`) |
| `system_administrator` | **`403 Forbidden`** (chỉ quản trị IAM/user/role/audit) | **`403 Forbidden`** |
| `facility_staff` | **`403 Forbidden`** | **`403 Forbidden`** |
| `storage_customer` | **`403 Forbidden`** | **`403 Forbidden`** |

---

## 2. Hợp đồng API & Payload

### 2.1. Thống kê giờ cao điểm (Peak Access Hours)

- **Endpoints** *(cùng 1 handler & policy `OperationsOrFacilityManager`, chọn route theo console)*:
  - `GET /api/operations/analytics/peak-access-hours`
  - `GET /api/v1/operations/analytics/peak-access-hours`
  - `GET /api/manager/analytics/peak-access-hours` *(alias thuận tiện cho `managerCoreService.js`)*

- **Query Parameters (`PeakAccessHoursQueryParameters`):**

| Tham số | Kiểu | Bắt buộc | Mặc định | Ghi chú |
| :--- | :--- | :-: | :--- | :--- |
| `facilityId` | `long` | Không | `null` | Operations bỏ trống = tất cả cơ sở; Manager bỏ trống = tất cả cơ sở được gán |
| `from` | `DateTimeOffset` (ISO-8601) | Không | `to - 30 days` | Phải `< to`; tối đa `MaxLookbackDays` (mặc định `366` ngày) |
| `to` | `DateTimeOffset` (ISO-8601) | Không | `UtcNow` | Nên gửi kèm offset hoặc `Z` (vd `2026-12-05T16:59:59Z`) |
| `result` | `string` | Không | `granted_and_denied` | Giá trị hợp lệ: `granted_and_denied`, `all` *(alias của `granted_and_denied`, vẫn loại `error`)*, `granted`, `denied`, `error` |

- **Response (`200 OK` — `ApiResponse<PeakAccessHoursResponseDto>`):**
```json
{
  "success": true,
  "message": "Retrieved peak access hours analytics successfully.",
  "data": {
    "facilityId": 1,
    "facilityName": "HCM Hub",
    "effectiveTimezone": "Asia/Ho_Chi_Minh",
    "scopedFacilityIds": [1],
    "from": "2026-11-05T00:00:00+00:00",
    "to": "2026-12-05T00:00:00+00:00",
    "resultFilter": "granted_and_denied",
    "slotDurationHours": 4,
    "totalGrantedCount": 142,
    "totalDeniedCount": 18,
    "totalErrorCount": 0,
    "totalEvents": 160,
    "totalCheckInCount": 24,
    "totalCheckOutCount": 15,
    "peakSlot": {
      "slotIndex": 2,
      "label": "08:00-12:00",
      "startHour": 8,
      "endHour": 12,
      "grantedCount": 52,
      "deniedCount": 6,
      "errorCount": 0,
      "totalEvents": 58,
      "checkInCount": 11,
      "checkOutCount": 4,
      "shiftCount": 30,
      "assignedStaffCount": 4,
      "shiftAssignmentCount": 45,
      "attendedAssignmentCount": 42
    },
    "peakCheckInSlot": {
      "slotIndex": 2,
      "label": "08:00-12:00",
      "startHour": 8,
      "endHour": 12,
      "grantedCount": 52,
      "deniedCount": 6,
      "errorCount": 0,
      "totalEvents": 58,
      "checkInCount": 11,
      "checkOutCount": 4,
      "shiftCount": 30,
      "assignedStaffCount": 4,
      "shiftAssignmentCount": 45,
      "attendedAssignmentCount": 42
    },
    "peakCheckOutSlot": {
      "slotIndex": 3,
      "label": "12:00-16:00",
      "startHour": 12,
      "endHour": 16,
      "grantedCount": 38,
      "deniedCount": 4,
      "errorCount": 0,
      "totalEvents": 42,
      "checkInCount": 7,
      "checkOutCount": 6,
      "shiftCount": 30,
      "assignedStaffCount": 4,
      "shiftAssignmentCount": 40,
      "attendedAssignmentCount": 39
    },
    "slots": [
      {
        "slotIndex": 0,
        "label": "00:00-04:00",
        "startHour": 0,
        "endHour": 4,
        "grantedCount": 4,
        "deniedCount": 1,
        "errorCount": 0,
        "totalEvents": 5,
        "checkInCount": 0,
        "checkOutCount": 0,
        "shiftCount": 30,
        "assignedStaffCount": 2,
        "shiftAssignmentCount": 30,
        "attendedAssignmentCount": 28
      }
      // ... luôn trả đủ 6 phần tử: 00:00-04:00, 04:00-08:00, 08:00-12:00, 12:00-16:00, 16:00-20:00, 20:00-24:00
    ]
  }
}
```

- **Lưu ý ngữ nghĩa các field quan trọng (để hiển thị label & tooltip chuẩn):**
  - `effectiveTimezone`: trả ID múi giờ (vd `Asia/Ho_Chi_Minh`, `America/New_York`) khi `scopedFacilityIds.length === 1`; trả `"per_facility"` khi gộp nhiều cơ sở *(mỗi cơ sở vẫn được quy đổi theo múi giờ riêng trước khi cộng vào slot)*. **FE tuyệt đối KHÔNG tự cộng/trừ offset trình duyệt lên `slots[].label`.**
  - `facilityName`: chỉ có giá trị khi truyền `facilityId` cụ thể; trả `null` khi bỏ trống `facilityId`.
  - `peakSlot`, `peakCheckInSlot`, `peakCheckOutSlot`: trả `null` khi tổng tương ứng (`totalEvents`, `totalCheckInCount`, `totalCheckOutCount`) bằng `0`. Nếu hòa, BE tie-break theo `slotIndex` nhỏ hơn (khung giờ sớm hơn).
  - **Tải phục vụ trực tiếp tại quầy (không bị ảnh hưởng bởi query `result`):**
    - `checkInCount` / `totalCheckInCount`: số lượt nhận kho lần đầu (`rental_agreements.checked_in_at` trong `[from, to]`).
    - `checkOutCount` / `totalCheckOutCount`: số lượt nghiệm thu / trả kho (`inspections` loại `check_out`/`move_out` đã `completed`, fallback sang `rental_agreements.checked_out_at` nếu hợp đồng chưa có biên bản hoàn tất — **không đếm trùng**).
    - `totalEvents` vẫn giữ nguyên là tổng từ `access_events` (`grantedCount + deniedCount + errorCount`) theo AC Nhóm 7.
  - **Phân biệt 4 chỉ số nhân sự trên mỗi slot** *(từ `staff_shifts` không `cancelled` & `shift_assignments` không `absent`)*:
    - `shiftCount`: số ca trực (`shiftId` distinct) giao với slot trong khoảng `[from, to]`.
    - `assignedStaffCount`: số nhân viên **distinct (`employeeId`)** được phân công giao với slot trong cả kỳ truy vấn.
    - `shiftAssignmentCount`: tổng số **lượt phân công `(shiftId, employeeId)`** giao với slot *(dùng chỉ số này để so sánh độ phủ ca giữa các khung giờ trên khoảng nhiều ngày)*.
    - `attendedAssignmentCount`: số lượt phân công **đã thực sự check-in ca** (`checkInAt != null`) giao với slot.

### 2.2. 7 Endpoint phân ca & tra cứu nhân sự dùng chung (`OperationsOrFacilityManager`)

Tất cả các endpoint dưới đây đều mở đồng thời trên `/api/operations/...`, `/api/v1/operations/...`, và alias cũ `/api/manager/...` *(backward-compatible 100% với `managerCoreService.js`)*:

| Method | Route Operations *(mới)* | Route Manager *(alias giữ nguyên)* | Mục đích |
| :--- | :--- | :--- | :--- |
| `GET` | `/api/operations/facilities/{facilityId}/shifts` | `/api/manager/facilities/{facilityId}/shifts` | Danh sách ca trực của cơ sở |
| `POST` | `/api/operations/facilities/{facilityId}/shifts` | `/api/manager/facilities/{facilityId}/shifts` | Tạo ca trực mới |
| `GET` | `/api/operations/facilities/{facilityId}/shift-roster` | `/api/manager/facilities/{facilityId}/shift-roster` | Lịch trực chi tiết (`fromDate`, `toDate`, `employeeId`) |
| `POST` | `/api/operations/facilities/{facilityId}/shift-assignments` | `/api/manager/facilities/{facilityId}/shift-assignments` | Phân công 1 nhân viên vào ca |
| `DELETE` | `/api/operations/facilities/{facilityId}/shift-assignments/{shiftId}/{employeeId}` | `/api/manager/facilities/{facilityId}/shift-assignments/{shiftId}/{employeeId}` | Gỡ nhân viên khỏi ca |
| `POST` | `/api/operations/facilities/{facilityId}/shift-assignments/batch-save` | `/api/manager/facilities/{facilityId}/shift-assignments/batch-save` | Lưu hàng loạt phân công ca |
| `GET` | `/api/operations/facilities/{facilityId}/staff` | `/api/manager/facilities/{facilityId}/staff` | Danh sách nhân viên thuộc cơ sở để gán ca |

### 2.3. Bảng mã lỗi cần xử lý trên UI

| Mã lỗi (`error.code`) | HTTP | Gợi ý hiển thị UI |
| :--- | :-: | :--- |
| `Operations.InvalidDates` | `400` | Thời gian kết thúc (`to`) phải lớn hơn thời gian bắt đầu (`from`). |
| `Operations.DateRangeTooLarge` | `400` | Hiển thị trực tiếp `error.message` *(tự động khớp `OperationsAnalyticsSettings:MaxLookbackDays`, mặc định 366 ngày)*. |
| `Operations.InvalidAccessEventResultFilter` | `400` | Bộ lọc kết quả không hợp lệ (chỉ chấp nhận `granted_and_denied`, `all`, `granted`, `denied`, `error`). |
| `Manager.NotAssignedToFacility` | `403` | Bạn chưa được phân công quản lý cơ sở này (hoặc chưa có cơ sở nào được gán). |
| `Manager.FacilityNotFound` | `404` | Không tìm thấy cơ sở được chọn. |
| *(RBAC `403` không có body code)* | `403` | Tài khoản không có quyền truy cập thống kê giờ cao điểm / phân ca (`Admin`, `Staff`, `Customer`). |
| *(JWT hết hạn)* | `401` | Điều hướng đăng nhập lại theo interceptor hiện có. |

---

## 3. Checklist FE ToDo chi tiết

### A. Sửa phân quyền & nạp danh sách cơ sở cho `business_operations_manager`
- [ ] **`FE/src/constants/roles.js`**:
  - Tách riêng `OPERATIONS_ROLES = [USER_ROLES.BUSINESS_OPERATIONS_MANAGER]` khỏi `FACILITY_MANAGER_ROLES = [USER_ROLES.FACILITY_MANAGER, USER_ROLES.MANAGER]` (hiện `MANAGER_ROLES` đang gộp cả 2 nên dễ gọi nhầm endpoint chỉ dành cho `FacilityManager`).
  - Bổ sung `[USER_ROLES.BUSINESS_OPERATIONS_MANAGER, "Business Operations Manager"]` vào `ROLE_OPTIONS` (xem thêm `BUSINESS_OPERATIONS_MANAGER_AND_RBAC_FE_TODO.md`).
- [ ] **`FE/src/context/ManagerFacilityContext.jsx`**:
  - Hiện chỉ fallback sang `adminFacilityService.getFacilities()` khi `isAdmin === true`; khi **`business_operations_manager`** đăng nhập, `GET /manager/my-facilities` trả `403` → danh sách cơ sở bị rỗng.
  - Cần bổ sung nhánh cho `isOperations`: nạp toàn bộ cơ sở từ `GET /operations/facilities?PageSize=...` (không gọi `/manager/my-facilities`).
  - **Không** chạy polling `managerService.getTransferRequests(facilityId)` khi user là `business_operations_manager` (endpoint duyệt chuyển kho chỉ dành cho `FacilityManagerOnly`, sẽ trả `403`).
- [ ] **`FE/src/routes/AppRoutes.jsx`**:
  - Cập nhật `allowedRoles` cho `/manager-shifts` *(và route analytics giờ cao điểm nếu tách riêng)* thành `[...OPERATIONS_ROLES, ...FACILITY_MANAGER_ROLES]` — **loại `ADMIN_ROLES`** để tránh Admin vào gặp `403`.
- [ ] **`FE/src/hooks/useManagementShell.js`**:
  - Tách nhánh sidebar cho `isOperations` (hiển thị mục **Giờ cao điểm** & **Phân ca** cùng nhóm quản lý vận hành hệ thống) và `isFacilityManager` (trong cơ sở được gán); không hiển thị cho `isAdmin`.

### B. Tầng API Client *(lưu ý `apiClient` đã gắn sẵn baseURL `/api`)*
- [ ] **`FE/src/api/managerCoreService.js`** *(và/hoặc `FE/src/api/operationsService.js`)*:
  - Thêm hàm `getPeakAccessHours(params = {})`:
    - Với Operations: `GET /operations/analytics/peak-access-hours` (chỉ gửi các query param có giá trị `facilityId`, `from`, `to`, `result`).
    - Với Manager: có thể dùng chung `/operations/analytics/peak-access-hours` hoặc `/manager/analytics/peak-access-hours`.
  - Giữ nguyên 7 hàm shift/staff sẵn có trong `managerCoreService.js` (`getShifts`, `createShift`, `getShiftRoster`, `createShiftAssignment`, `deleteShiftAssignment`, `batchSaveShiftAssignments`, `getStaff`) — **đã hoạt động cho cả `business_operations_manager` và `facility_manager`** (tùy chọn chuyển sang prefix `/operations/facilities/...` khi gọi từ Operations console để rõ ngữ nghĩa).

### C. Component thống kê dùng chung (`FE/src/components/PeakAccessHoursPanel.jsx`)
> **Lưu ý thư viện:** `FE/package.json` **chưa cài thư viện chart** (`recharts`/`chart.js`). Nên dựng **biểu đồ cột chồng (stacked bar) bằng SVG/CSS + Tailwind** để nhẹ bundle và đồng bộ UI hiện có.

- [ ] **Thanh bộ lọc:**
  - **Cơ sở:**
    - `business_operations_manager`: dropdown có option *"Toàn hệ thống"* (`facilityId = null`) + danh sách cơ sở.
    - `facility_manager`: chọn 1 cơ sở được gán (nếu quản lý `> 1` cơ sở, có thể thêm option *"Tất cả cơ sở của tôi"* với `facilityId = null`).
  - **Khoảng thời gian:** preset nhanh `7 ngày`, `30 ngày` *(mặc định, khớp BE)*, `90 ngày` + chọn tùy chỉnh `from` / `to` (validate `from < to` trước khi gọi API; hiển thị rõ `error.message` nếu vượt `MaxLookbackDays`).
  - **Bộ lọc kết quả (`result`):** segmented control / select:
    - `granted_and_denied` — **Mặc định (Granted + Denied, loại Error)**
    - `granted` — **Chỉ thành công (Granted)**
    - `denied` — **Chỉ bị từ chối (Denied)**
    - `error` — **Chỉ lỗi thiết bị/hệ thống (Error)** *(tùy chọn phụ)*
- [ ] **Hàng thẻ KPI tóm tắt:**
  - Tổng lượt ra/vào (`totalEvents`), tách nhỏ `Granted` (`totalGrantedCount`) / `Denied` (`totalDeniedCount`) *(+ `Error` khi lọc `error`)*.
  - Tổng **Check-in nhận kho (`totalCheckInCount`)** & **Check-out trả kho (`totalCheckOutCount`)** — kèm khung cao điểm tương ứng (`peakCheckInSlot.label`, `peakCheckOutSlot.label`).
  - Khung giờ ra/vào cao điểm (`peakSlot.label` & `peakSlot.totalEvents` lượt; nếu `peakSlot === null` hiện empty state *"Chưa có dữ liệu truy cập"*).
  - Badge múi giờ (`effectiveTimezone`): nếu là `"per_facility"` hiển thị nhãn *"Theo giờ từng cơ sở"* kèm tooltip giải thích.
- [ ] **Biểu đồ & bảng chi tiết 6 slot (`00:00-04:00` → `20:00-24:00`):**
  - Cho phép chuyển tab / toggle chế độ biểu đồ: **Ra/vào kho (`access_events`)** (`grantedCount` + `deniedCount`) và **Bàn giao tại quầy (cần Staff)** (`checkInCount` + `checkOutCount`), hoặc vẽ song song. Đánh dấu nổi bật `peakSlot` / `peakCheckInSlot` / `peakCheckOutSlot`.
  - Bảng đối chiếu nhân sự thực tế: hiển thị `label`, `grantedCount`, `deniedCount`, *(cột `errorCount` khi lọc `error`)*, `totalEvents`, **`checkInCount`**, **`checkOutCount`**, `shiftCount`, `assignedStaffCount` *(tooltip: số NV distinct)*, `shiftAssignmentCount` *(tooltip: tổng lượt phân công)*, `attendedAssignmentCount` *(tooltip: lượt đã check-in ca)*.
  - Đánh dấu cảnh báo trực quan cho slot có **lượt check-in/check-out hoặc truy cập > 0 nhưng `shiftAssignmentCount === 0`** (chưa có nhân sự phân công) hoặc tỷ lệ tải trên mỗi lượt phân công cao.
  - Nút CTA **"Điều chỉnh phân ca"** → điều hướng sang `/manager-shifts` với đúng `facilityId` đang lọc *(nếu đang chọn "Toàn hệ thống", nhắc chọn 1 cơ sở cụ thể trước khi phân ca)*.

### D. Tích hợp vào các màn hình hiện có
- [ ] **`FE/src/pages/ManagerDashboard.jsx`**: nhúng `PeakAccessHoursPanel` (theo `facilityId` đang active) kèm link nhanh sang `/manager-shifts`.
- [ ] **`FE/src/pages/ManagerShifts.jsx`**: bổ sung panel thu gọn *"Tham khảo giờ cao điểm (30 ngày gần nhất)"* ngay phía trên lịch kéo-thả ca (`SHIFT_PRESETS`: Morning `06:00-14:00`, Afternoon `14:00-22:00`, Night `22:00-06:00`, 24h) để người quản lý vừa xem tải truy cập từng slot 4 giờ vừa `batch-save` ca trực.
- [ ] **Operations Dashboard / Reports** *(nếu đã dựng theo `BUSINESS_OPERATIONS_MANAGER_AND_RBAC_FE_TODO.md`)*: nhúng `PeakAccessHoursPanel` mặc định ở chế độ **Toàn hệ thống** (`facilityId = null`).

### E. Lưu ý chất lượng dữ liệu `access_events` (liên quan Nhóm 4)
- [ ] Nhớ xử lý mục tách `Inventory (storedItems)` ra khỏi `{isUnitUnlocked ? ...}` trong `FE/src/pages/CustomerStoragePass.jsx` (đã ghi ở [GROUP4_STORED_ITEMS_HISTORY_AND_VERIFICATION_FE_TODO.md](./GROUP4_STORED_ITEMS_HISTORY_AND_VERIFICATION_FE_TODO.md)) để tránh khách nhập PIN từ xa chỉ để xem danh sách đồ, làm tăng ảo số lượt `granted` trong thống kê giờ cao điểm.

---

## 4. Checklist kiểm thử nhanh FE sau khi nối API

1. **Đăng nhập `business_operations_manager`:** mở thống kê giờ cao điểm mặc định (không truyền `facilityId`) → trả dữ liệu gộp toàn hệ thống, `effectiveTimezone = "per_facility"` (nếu `> 1` cơ sở), 6 slot `00:00-04:00` → `20:00-24:00`; lọc riêng 1 cơ sở → `facilityName` & `effectiveTimezone` đổi đúng theo cơ sở đó.
2. **Phân ca bởi `business_operations_manager`:** mở `/manager-shifts`, đổi qua lại nhiều cơ sở khác nhau → tải được danh sách staff, roster, tạo ca và `batch-save` phân công thành công (không dính `403` từ `/manager/my-facilities` hay polling `transfer-requests`).
3. **Đăng nhập `facility_manager`:** chỉ thấy cơ sở được gán; nếu cố sửa query/URL sang `facilityId` cơ sở khác → hiển thị thông báo `403 Manager.NotAssignedToFacility`.
4. **Đăng nhập `system_administrator` / `facility_staff` / `storage_customer`:** không thấy menu giờ cao điểm/phân ca; truy cập trực tiếp bị chặn route guard (và API trả `403`).
5. **Bộ lọc `result`:** mặc định `granted_and_denied` không cộng sự kiện `error`; chuyển sang `granted` → `deniedCount === 0`; chuyển sang `denied` → `grantedCount === 0`; chuyển sang `error` → chỉ hiện `errorCount`. **Xác nhận `checkInCount` & `checkOutCount` giữ nguyên không bị lọc theo `result`.**
6. **Khoảng thời gian & validation:** chọn `from >= to` → chặn & báo lỗi; chọn khoảng `> 366` ngày → hiển thị đúng `error.message` từ `Operations.DateRangeTooLarge`; khoảng không có dữ liệu → hiển thị 6 slot giá trị `0` và `peakSlot` / `peakCheckInSlot` / `peakCheckOutSlot` empty state.
7. **Không lệch múi giờ trên UI:** đổi timezone máy/trình duyệt khác với `Facility.Timezone` → nhãn 6 slot (`00:00-04:00` … `20:00-24:00`) và số liệu từng slot giữ nguyên như BE trả về.
8. **Không đếm trùng check-out:** hoàn tất biên bản nghiệm thu `check_out` rồi finalize trả kho cho cùng 1 hợp đồng → `totalCheckOutCount` chỉ tăng `1`.

---

## 5. Trạng thái kiểm thử BE
- Đã chạy và pass **84/84** test mục tiêu (**0 warnings, 0 errors**): `PeakAccessHoursGroup7Tests`, `BusinessOperationsRoleSeparationTests`, `OperationsAuthorizationTests`, `FacilityManagerServiceTests`, `ShiftSwapGroup5Tests`.
