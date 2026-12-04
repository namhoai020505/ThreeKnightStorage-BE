# Group 5 — Đổi Ca Ngang 1-1 Cho Staff (`Shift Swap`) (FE ToDo)

Tài liệu bàn giao API BE và danh sách công việc chi tiết cho FE theo **Nhóm 5 (`AC-5.1` – `AC-5.3`)**.

---

## 1. Tóm tắt nghiệp vụ BE đã hoàn tất

1. **Chỉ hỗ trợ đổi ngang 1-1 (`AC-5.1`):**
   - Đổi giữa **ca X** (`scheduled`) của **Staff A** với **ca Y** (`scheduled`) của **Staff B** trong **cùng một cơ sở**.
   - **Không** có luồng nhường ca một chiều (giveaway) và **không** có luồng khẩn cấp sát giờ.
2. **Quy trình 2 cấp bắt buộc (`AC-5.1`, `AC-5.3`):**
   - `pending_peer` (Staff A tạo yêu cầu) → **Staff B chấp thuận** (`peer_accepted`) → **Manager đúng cơ sở duyệt** (`manager_approved`).
   - Manager **không thể duyệt** khi Staff B chưa chấp thuận (`409 ShiftSwap.PeerApprovalRequired`).
   - Chỉ khi Manager bấm duyệt thành công, BE mới hoán đổi nguyên tử hai bản ghi `ShiftAssignments` trong 1 transaction (và ghi `AuditLog`). Mọi thao tác từ chối/hủy (`peer_rejected`, `manager_rejected`, `cancelled`) **không** làm thay đổi lịch phân ca hiện tại.
3. **Hạn chót cấu hình được (`AC-5.2`):**
   - Yêu cầu phải gửi trước giờ bắt đầu của **cả hai ca** tối thiểu `ShiftSwapSettings:CutoffHours` (mặc định **`12` giờ**). Vi phạm trả `400/422` (`ShiftSwap.CutoffDeadlinePassed`) với message động theo số giờ cấu hình.
4. **Kiểm tra trạng thái & trùng ca hai chiều (`AC-5.2`, `AC-5.3`):**
   - Cả 2 ca phải sắp diễn ra (không `cancelled`/`completed`) và cả 2 `ShiftAssignments` phải còn `scheduled`.
   - Trước khi tạo và trước khi Manager duyệt đều kiểm tra trùng giờ ca theo **cả 2 chiều** (Staff A nhận ca Y không trùng ca khác của A; Staff B nhận ca X không trùng ca khác của B) — nếu trùng trả `409 Manager.OverlappingShiftAssignment`.
5. **SQL Migration cần chạy trên DB có sẵn:**
   - `DB/Migration_Add_ShiftSwapRequests.sql` (idempotent — tạo bảng `[core].[shift_swap_requests]` và các CHECK constraint / index).

---

## 2. Hợp đồng API & Payload

### 2.1. `ShiftSwapRequestDto`
```json
{
  "id": 15,
  "facilityId": 1,
  "facilityName": "Thu Duc Hub",
  "requesterEmployeeId": 20,
  "requesterEmployeeCode": "STF-A",
  "requesterEmployeeName": "Staff Alpha",
  "requesterShiftId": 100,
  "requesterShiftName": "Ca Sáng 07/12",
  "requesterShiftStartsAt": "2026-12-07T01:00:00Z",
  "requesterShiftEndsAt": "2026-12-07T09:00:00Z",
  "targetEmployeeId": 21,
  "targetEmployeeCode": "STF-B",
  "targetEmployeeName": "Staff Beta",
  "targetShiftId": 101,
  "targetShiftName": "Ca Chiều 08/12",
  "targetShiftStartsAt": "2026-12-08T06:00:00Z",
  "targetShiftEndsAt": "2026-12-08T14:00:00Z",
  "status": "pending_peer",
  "reason": "Có việc gia đình buổi sáng",
  "peerRespondedAt": null,
  "peerResponseNote": null,
  "managerReviewedBy": null,
  "managerReviewedByName": null,
  "managerReviewedAt": null,
  "managerDecisionNote": null,
  "createdAt": "2026-12-05T06:00:00Z",
  "updatedAt": "2026-12-05T06:00:00Z"
}
```
- Các giá trị `status`:
  - `pending_peer`: Chờ đồng nghiệp chấp thuận
  - `peer_accepted`: Đồng nghiệp đã đồng ý, chờ Manager duyệt
  - `peer_rejected`: Đồng nghiệp từ chối
  - `manager_approved`: Manager đã duyệt (đã hoán đổi lịch ca)
  - `manager_rejected`: Manager từ chối
  - `cancelled`: Người gửi tự hủy

### 2.2. Endpoint cho Staff (`/api/staff`, Role: `facility_staff`, `facility_manager`)
1. **Xem danh sách yêu cầu đổi ca của tôi (gửi đi & nhận được):**
   - `GET /api/staff/shift-swaps?facilityId={optional}&status={optional}`
   - Response: `ApiResponse<ShiftSwapRequestDto[]>`
2. **Tạo yêu cầu đổi ca ngang 1-1:**
   - `POST /api/staff/shift-swaps`
   - Body (`CreateShiftSwapRequest`):
     ```json
     {
       "requesterShiftId": 100,
       "targetShiftId": 101,
       "targetEmployeeId": 21,
       "reason": "Có việc gia đình buổi sáng"
     }
     ```
   - Response: `201 Created` — `ApiResponse<ShiftSwapRequestDto>`
3. **Đồng nghiệp chấp thuận / từ chối (chỉ `targetEmployeeId`):**
   - `POST /api/staff/shift-swaps/{swapRequestId}/respond`
   - Body (`RespondShiftSwapRequest`):
     ```json
     {
       "accept": true,
       "note": "Đồng ý đổi ngang"
     }
     ```
   - Response: `200 OK` — `ApiResponse<ShiftSwapRequestDto>`
4. **Người gửi tự hủy (chỉ `requesterEmployeeId`, khi đang `pending_peer` hoặc `peer_accepted`):**
   - `POST /api/staff/shift-swaps/{swapRequestId}/cancel`
   - Response: `200 OK` — `ApiResponse<ShiftSwapRequestDto>`

### 2.3. Endpoint cho Facility Manager (`/api/manager`, Role: `facility_manager`)
1. **Danh sách yêu cầu đổi ca theo cơ sở:**
   - `GET /api/manager/facilities/{facilityId}/shift-swaps?status={optional}`
   - Response: `ApiResponse<ShiftSwapRequestDto[]>`
2. **Duyệt hoặc từ chối yêu cầu đổi ca:**
   - `POST /api/manager/shift-swaps/{swapRequestId}/decide`
   - Body (`ManagerDecideShiftSwapRequest`):
     ```json
     {
       "decision": "approved",
       "note": "Đã kiểm tra lịch và duyệt đổi ca"
     }
     ```
     (`decision`: `"approved"` | `"rejected"`)
   - Response: `200 OK` — `ApiResponse<ShiftSwapRequestDto>`

### 2.4. Bảng mã lỗi cần hiển thị rõ trên UI
| Mã lỗi (`error.code`) | HTTP | Gợi ý hiển thị UI |
| --- | --- | --- |
| `ShiftSwap.CutoffDeadlinePassed` | 400/422 | Hiển thị trực tiếp `error.message` từ BE (tự khớp số giờ cutoff cấu hình, mặc định 12 giờ). |
| `ShiftSwap.DifferentFacilityNotAllowed` | 400/422 | Hai ca trực và hai nhân viên phải thuộc cùng một cơ sở. |
| `ShiftSwap.AssignmentNotScheduled` | 409 | Một trong hai ca không còn ở trạng thái `scheduled`. |
| `ShiftSwap.ShiftNotEligibleForSwap` | 409 | Chỉ được đổi các ca sắp diễn ra chưa bị hủy/hoàn tất. |
| `Manager.OverlappingShiftAssignment` | 409 | Sau khi đổi sẽ bị trùng khung giờ với ca trực khác của một trong hai nhân viên. |
| `ShiftSwap.PeerApprovalRequired` | 409 | Không thể duyệt khi đồng nghiệp được nhờ đổi chưa chấp thuận. |
| `ShiftSwap.OpenSwapAlreadyExists` | 409 | Ca trực này đang nằm trong một yêu cầu đổi ca chưa xử lý. |
| `ShiftSwap.NotTargetEmployee` / `NotRequesterEmployee` / `Manager.NotAssignedToFacility` | 403 | Bạn không có quyền thực hiện thao tác này. |

---

## 3. Checklist FE ToDo chi tiết

### A. Tầng API Client
- [ ] **`FE/src/api/staffShiftService.js`**:
  - `getShiftSwaps({ facilityId, status })` → `GET /api/staff/shift-swaps`
  - `createShiftSwap(payload)` → `POST /api/staff/shift-swaps`
  - `respondShiftSwap(swapRequestId, { accept, note })` → `POST /api/staff/shift-swaps/${swapRequestId}/respond`
  - `cancelShiftSwap(swapRequestId)` → `POST /api/staff/shift-swaps/${swapRequestId}/cancel`
- [ ] **`FE/src/api/managerCoreService.js`**:
  - `getFacilityShiftSwaps(facilityId, status)` → `GET /api/manager/facilities/${facilityId}/shift-swaps`
  - `decideShiftSwap(swapRequestId, { decision, note })` → `POST /api/manager/shift-swaps/${swapRequestId}/decide`

### B. Màn hình Staff (`FE/src/components/StaffShiftSchedule.jsx` & `FE/src/pages/StaffDashboard.jsx`)
- [ ] **Nút "Đổi ca ngang" trên từng ca `scheduled` (còn > 12h trước giờ vào ca):**
  - Mở modal chọn **đồng nghiệp cùng cơ sở** và **ca `scheduled` tương ứng của đồng nghiệp** (bắt buộc chọn đủ cả 2 trường — không cho gửi nhường ca 1 chiều), nhập lý do `reason`.
  - Disable/gắn tooltip nếu ca còn `< 12 giờ` hoặc không phải `scheduled`.
- [ ] **Khu vực "Yêu cầu đổi ca" (2 tab: *Gửi đi* / *Nhận được*):**
  - Tab **Nhận được** (`targetEmployeeId === currentUserId` & `status === "pending_peer"`): hiển thị nút **Chấp thuận** và **Từ chối** kèm ô nhập ghi chú phản hồi (`note`).
  - Tab **Gửi đi** (`requesterEmployeeId === currentUserId` & `status` thuộc `pending_peer` / `peer_accepted`): hiển thị nút **Hủy yêu cầu**.
  - Hiển thị badge trạng thái rõ ràng (`Chờ đồng nghiệp`, `Chờ Manager duyệt`, `Đã đổi ca`, `Đồng nghiệp từ chối`, `Manager từ chối`, `Đã hủy`).
  - Sau khi `manager_approved`, reload lại danh sách ca `GET /api/staff/shifts`.

### C. Màn hình Manager (`FE/src/pages/ManagerShifts.jsx`)
- [ ] **Tab "Duyệt đổi ca" theo `facilityId` đang chọn:**
  - Lọc nhanh theo trạng thái (mặc định ưu tiên `peer_accepted` — danh sách chờ Manager duyệt).
  - Hiển thị rõ cặp ca hoán đổi: `[Staff A: Ca X] ⇄ [Staff B: Ca Y]`, thời gian ca, lý do, ghi chú chấp thuận của Staff B.
  - Chỉ bật nút **Duyệt** khi `status === "peer_accepted"` (với `pending_peer` chỉ hiển thị trạng thái *"Đang chờ đồng nghiệp xác nhận"* hoặc cho phép **Từ chối**).
  - Sau khi duyệt thành công, reload cả bảng yêu cầu đổi ca và **Shift Roster** (`GET /api/manager/facilities/{facilityId}/shift-roster`) để thấy lịch mới ngay lập tức.

---

## 4. Checklist kiểm thử nhanh FE sau khi nối API
1. Staff A gửi yêu cầu đổi ca X (cách > 12h) với ca Y (cách > 12h) của Staff B cùng cơ sở → trạng thái `pending_peer`, lịch ca chưa đổi.
2. Staff A thử gửi đổi ca sát giờ (< 12h) → UI hiện lỗi cutoff từ BE.
3. Manager nhìn thấy yêu cầu `pending_peer` → không bấm duyệt được (nếu gọi API trả `409 ShiftSwap.PeerApprovalRequired`).
4. Staff B bấm **Chấp thuận** → chuyển `peer_accepted`, lịch ca vẫn chưa đổi.
5. Manager bấm **Duyệt** → chuyển `manager_approved`, Shift Roster của cả Staff A và Staff B hoán đổi ngay lập tức.
6. Thử trường hợp Staff B từ chối / Staff A hủy / Manager từ chối → trạng thái cập nhật đúng và lịch ca giữ nguyên.
