# Group 4 — Khai Báo Hàng Lưu Kho, Lịch Sử Thay Đổi, Snapshot Sự Cố & Xác Minh Thực Tế (FE ToDo)

Tài liệu bàn giao API BE và danh sách công việc chi tiết cho FE theo **Nhóm 4 (`AC-4.1` – `AC-4.5`)**.

---

## 1. Tóm tắt thay đổi BE đã hoàn tất

1. **Không giới hạn số món theo loại kho (`AC-4.1`):**
   - Bỏ hoàn toàn mọi suy diễn quota số món theo Small/Medium/Large.
   - **Không** hiển thị thanh sức chứa thể tích/trọng lượng hay cảnh báo quá tải tự động (chưa chốt chính sách ở Decision Gate).
2. **Giữ nguyên validation cốt lõi (`AC-4.2`):**
   - `itemName` bắt buộc, `quantity > 0`, `estimatedValue >= 0` (hoặc `null`), đúng `category` / `riskClassification`, chặn từ khóa hàng cấm (`ProhibitedKeywords`).
3. **CRUD sau check-in + Lịch sử bất biến (`AC-4.3`):**
   - Customer được thêm/sửa/xóa hàng lưu kho khi hợp đồng `active` hoặc `expiring_soon` (kể cả sau check-in và khi đang có ticket sự cố mở, **không** cần Staff duyệt CRUD).
   - Mọi thao tác `CREATE` / `UPDATE` / `DELETE` / `VERIFY` ghi lịch sử bất biến vào `core.audit_logs` (`oldValuesJson`, `newValuesJson`, người thực hiện, vai trò, thời gian).
   - Khi Customer sửa một món đã từng được Staff xác minh, trạng thái món tự động **reset về `unverified` (`customer_declared`)**; bản xác minh cũ vẫn được giữ trong lịch sử.
4. **Snapshot bất biến khi tạo ticket sự cố (`AC-4.3`, `AC-4.5`):**
   - Món ở trạng thái `unverified` **không** chặn Customer tạo ticket sự cố / khiếu nại.
   - Khi Customer tạo ticket gắn với `agreementId`, BE tự chụp snapshot danh mục `stored_items` tại đúng thời điểm đó (`EntityType = StoredItemSnapshot`) và trả về trong `SupportTicketDetailDto.storedItemsSnapshot`. Mọi chỉnh sửa/xóa sau đó **không** làm thay đổi snapshot của ticket.
5. **Staff xác minh thực tế từng món (`AC-4.4`):**
   - Chỉ `facility_staff` hoặc `facility_manager` được phân công **đúng cơ sở** của hợp đồng mới xem và xác minh được.
   - **Bắt buộc hợp đồng đã có ít nhất 1 biên bản kiểm tra thực tế (`Inspection` trạng thái `completed`)** trước khi bấm xác minh; lưu `verifiedBy`, `verifiedByName`, `verifiedAt`, `verificationNote`, `verifiedInspectionId`.
6. **SQL Migration cần chạy trên DB có sẵn:**
   - `DB/Migration_Add_StoredItems.sql` (idempotent — tự thêm các cột `declaration_source`, `verification_status`, `verified_by`, `verified_at`, `verification_note`, `verified_inspection_id`).

---

## 2. Hợp đồng API & Payload mới

### 2.1. Trường mới trên `StoredItemDto` (backward-compatible)
Áp dụng cho toàn bộ response trả `StoredItemDto` (Customer, Staff, Manager, Ticket Snapshot):

```json
{
  "id": 12,
  "agreementId": 500,
  "itemName": "Két sắt mini",
  "category": "personal",
  "description": "Két khóa cơ màu xám",
  "quantity": 1,
  "estimatedValue": 5000000,
  "riskClassification": "high_value",
  "photoUrl": null,
  "declaredAt": "2026-12-05T05:00:00Z",
  "updatedAt": "2026-12-05T05:30:00Z",
  "locationNote": "Góc trái tầng dưới",
  "declarationSource": "customer_declared",
  "verificationStatus": "verified",
  "verifiedBy": 20,
  "verifiedByName": "Nguyễn Văn Staff",
  "verifiedAt": "2026-12-05T05:30:00Z",
  "verificationNote": "Đã đối chiếu thực tế 01 két sắt khóa kín bên ngoài; không kiểm đếm bên trong.",
  "verifiedInspectionId": 701
}
```

- `declarationSource`: `"customer_declared"`
- `verificationStatus`: `"unverified"` | `"verified"`

### 2.2. Endpoint lịch sử thay đổi cho Customer
- `GET /api/customer/rentals/{agreementId}/items/history?itemId={optional}`
- (V1 alias) `GET /api/v1/rentals/{agreementId}/items/history?itemId={optional}`
- **Role:** `storage_customer` (chỉ hợp đồng thuộc chính khách).
- **Response (`ApiResponse<StoredItemHistoryEntryDto[]>`):**
```json
[
  {
    "auditLogId": 1005,
    "storedItemId": 12,
    "agreementId": 500,
    "action": "VERIFY",
    "actorUserId": 20,
    "actorRole": "facility_staff",
    "actorName": "Nguyễn Văn Staff",
    "oldValuesJson": "{...}",
    "newValuesJson": "{...}",
    "occurredAt": "2026-12-05T05:30:00Z"
  }
]
```
- Các giá trị `action`: `"CREATE"`, `"UPDATE"`, `"DELETE"`, `"VERIFY"`.

### 2.3. Snapshot hàng lưu kho trong chi tiết Ticket Customer
- `GET /api/customer/support-tickets/{ticketId}`
- Bổ sung field optional `storedItemsSnapshot` trong `SupportTicketDetailDto`:
```json
{
  "id": 88,
  "ticketNo": "TCK-20261205-AB12CD",
  "agreementId": 500,
  "storedItemsSnapshot": {
    "auditLogId": 1010,
    "ticketId": 88,
    "agreementId": 500,
    "capturedAt": "2026-12-05T05:40:00Z",
    "totalItemsCount": 3,
    "totalEstimatedValue": 28000000,
    "items": [ "...StoredItemDto[]" ]
  }
}
```
- Trả `null` nếu ticket cũ trước khi có tính năng hoặc ticket không gắn `agreementId`.

### 2.4. Endpoint Staff / Manager xem & xác minh hàng lưu kho
- **Base route:** `/api/staff` — **Role:** `facility_staff`, `facility_manager` (đúng cơ sở của hợp đồng; khác cơ sở trả `403 Staff.NotAssignedToFacility`).
1. **Danh sách hàng lưu kho của hợp đồng:**
   - `GET /api/staff/agreements/{agreementId}/items`
   - Response: `ApiResponse<RentalStoredItemsResponseDto>`
2. **Lịch sử thay đổi hàng lưu kho của hợp đồng:**
   - `GET /api/staff/agreements/{agreementId}/items/history?itemId={optional}`
   - Response: `ApiResponse<StoredItemHistoryEntryDto[]>`
3. **Xác minh thực tế từng món:**
   - `POST /api/staff/agreements/{agreementId}/items/{itemId}/verify`
   - Body (`VerifyStoredItemRequest`, cả 2 field đều optional):
     ```json
     {
       "inspectionId": 701,
       "verificationNote": "Đã đối chiếu thực tế lúc bàn giao, còn nguyên thùng."
     }
     ```
     - Nếu bỏ trống `inspectionId`, BE tự gắn với biên bản `Inspection` trạng thái `completed` mới nhất của hợp đồng.
     - Nếu hợp đồng **chưa có** `Inspection` nào ở trạng thái `completed` → trả **`409 Conflict`** với mã lỗi `StoredItem.PhysicalInspectionRequired`.
     - Nếu `verificationNote` > 500 ký tự → trả **`400/422`** (`StoredItem.VerificationNoteTooLong`).
   - Response: `ApiResponse<StoredItemDto>`

### 2.5. Chi tiết hợp đồng của Manager
- `GET /api/manager/agreements/{agreementId}`: mảng `storedItems` đã tự động kèm đầy đủ `declarationSource`, `verificationStatus`, `verifiedBy`, `verifiedByName`, `verifiedAt`, `verificationNote`, `verifiedInspectionId`.

---

## 3. Checklist FE ToDo chi tiết

### A. Tầng API Client (`FE/src/api/*` & `FE/src/services/api/*`)
- [ ] **`FE/src/api/customerRentalService.js`** và **`FE/src/services/api/rentalApi.js`**:
  - Thêm `getStoredItemHistory(agreementId, itemId)` gọi `GET /api/customer/rentals/${agreementId}/items/history` (hoặc `/v1/rentals/${agreementId}/items/history`).
- [ ] **`FE/src/services/api/staffRentalApi.js`**:
  - Thêm `getAgreementStoredItems(agreementId)` → `GET /api/staff/agreements/${agreementId}/items`.
  - Thêm `getAgreementStoredItemHistory(agreementId, itemId)` → `GET /api/staff/agreements/${agreementId}/items/history`.
  - Thêm `verifyStoredItem(agreementId, itemId, payload)` → `POST /api/staff/agreements/${agreementId}/items/${itemId}/verify`.

### B. Màn hình Customer (`FE/src/pages/CustomerStoragePass.jsx` & `FE/src/pages/CustomerSupport.jsx`)
- [ ] **Tách tách biệt "Xem/Quản lý danh mục đồ (`Inventory`)" khỏi trạng thái "Mở khóa ô kho (`isUnitUnlocked`)" (`CustomerStoragePass.jsx`):**
  - Hiện tại khối `Inventory (storedItems)` đang bị bọc trong `{isUnitUnlocked ? (...) : ...}` khiến khách ở nhà chỉ muốn xem lại danh sách đồ phải nhập PIN mở khóa và **vô tình bắn `POST .../unlock` ghi oan 1 lượt ra/vào kho vào `core.access_events`**.
  - Đưa khối `Inventory (storedItems)` + nút xem lịch sử ra hiển thị trực tiếp cho hợp đồng `active`/`expiring_soon` (**không** phụ thuộc `isUnitUnlocked`).
  - Giữ riêng nút **"Mở khóa ô kho (Nhập PIN)"** đúng nghĩa thao tác mở khóa cửa kho tại cơ sở (mô phỏng smart lock) để nhật ký ra vào `access_events` phản ánh chính xác lượt mở cửa.
- [ ] **Badge nguồn khai báo & trạng thái xác minh trên từng món (`CustomerStoragePass.jsx`):**
  - `unverified`: badge vàng/xám **"Khách tự khai • Chưa xác minh"**.
  - `verified`: badge xanh **"Đã xác minh bởi {verifiedByName} lúc {formatDateTime(verifiedAt)}"** kèm tooltip/dòng phụ hiển thị `verificationNote` (nếu có).
- [ ] **Cảnh báo nhẹ khi sửa món đã `verified`:**
  - Trong modal sửa `StoredItem`, nếu món đang `verified`, hiển thị note nhỏ: *"Khi lưu thay đổi, món đồ sẽ chuyển lại trạng thái Chưa xác minh cho tới lần kiểm tra thực tế tiếp theo (lịch sử xác minh cũ vẫn được lưu)."*
- [ ] **Không thêm quota món / thanh sức chứa giả:**
  - Xác nhận form khai báo không giới hạn số lượng dòng/món theo loại kho Small/Medium/Large và không chặn nút Thêm/Sửa/Xóa khi khách đang có ticket mở.
- [ ] **Drawer/Modal "Lịch sử khai báo" (`GET .../items/history`):**
  - Hiển thị timeline `CREATE` / `UPDATE` / `DELETE` / `VERIFY` (ai thao tác, vai trò, thời điểm, diff tóm tắt từ `oldValuesJson` → `newValuesJson`, kể cả các món đã xóa).
- [ ] **Hiển thị Snapshot trên chi tiết Ticket (`CustomerSupport.jsx`):**
  - Nếu `ticketDetail.storedItemsSnapshot` khác `null`, render section **"Danh mục tài sản tại thời điểm gửi yêu cầu ({capturedAt})"** (read-only, nêu rõ tổng số lượng, tổng giá trị ước tính và trạng thái `verified`/`unverified` của từng món lúc gửi ticket).

### C. Màn hình Staff (`FE/src/pages/StaffDashboard.jsx` & màn hình chi tiết hợp đồng / bàn giao / kiểm tra)
- [ ] **Xem danh mục hàng lưu kho & lịch sử theo hợp đồng:**
  - Từ danh sách bàn giao/kiểm tra hoặc chi tiết ô kho đang thuê (`agreementId`), cho phép mở tab/modal **Hàng lưu kho** gọi `GET /api/staff/agreements/{agreementId}/items` và tab **Lịch sử khai báo** gọi `GET /api/staff/agreements/{agreementId}/items/history`.
- [ ] **Hành động "Xác minh thực tế" từng món:**
  - Nút **"Xác minh món này"** trên từng dòng `StoredItem` (cho phép xác minh lại nếu muốn cập nhật ghi chú/biên bản mới).
  - Modal xác minh gồm:
    - Chọn biên bản kiểm tra (`inspectionId`, tùy chọn — mặc định dùng biên bản `completed` gần nhất của hợp đồng).
    - Ô nhập `verificationNote` (tối đa 500 ký tự, placeholder gợi ý: *"VD: Đã đối chiếu bên ngoài 01 két sắt khóa kín; không kiểm đếm bên trong."*).
  - Xử lý lỗi `409 StoredItem.PhysicalInspectionRequired`: hiển thị thông báo rõ *"Hợp đồng chưa có biên bản kiểm tra thực tế hoàn tất. Vui lòng hoàn tất kiểm tra bàn giao/hiện trường trước khi xác minh món đồ."*
  - Xử lý lỗi `403 Staff.NotAssignedToFacility`: ẩn/báo không có quyền truy cập cơ sở này.

### D. Màn hình Manager (`FE/src/pages/ManagerAgreementDetailPage.jsx`)
- [ ] **Cập nhật bảng `storedItems` trong chi tiết hợp đồng Manager:**
  - Hiển thị thêm cột/badge `verificationStatus` (`Chưa xác minh` / `Đã xác minh bởi {verifiedByName} • {verifiedAt}`) và `verificationNote`.
  - Thêm nút **"Xem lịch sử thay đổi"** (gọi `GET /api/staff/agreements/{agreementId}/items/history` — role `facility_manager` đã được cấp quyền trên route này) và cho phép Manager xác minh thực tế nếu cần.

---

## 4. Checklist kiểm thử nhanh FE sau khi nối API
1. Customer tạo 10+ món nhỏ trên kho Small → thành công, tất cả hiển thị `Chưa xác minh`.
2. Customer nhập món có `quantity = 0`, `estimatedValue = -1000`, hoặc tên chứa `"chất nổ"` → hiện lỗi validation BE.
3. Customer mở ticket `stored_item` khi đồ đang `unverified` → tạo thành công; mở chi tiết ticket thấy đúng `storedItemsSnapshot`.
4. Trong lúc ticket đang mở, Customer sửa và xóa món → vẫn lưu được; xem lại chi tiết ticket thì `storedItemsSnapshot` **không đổi**, xem lịch sử thấy đủ `CREATE` / `UPDATE` / `DELETE`.
5. Staff bấm xác minh khi hợp đồng chưa có `Inspection` `completed` → hiện lỗi `StoredItem.PhysicalInspectionRequired`.
6. Sau khi có `Inspection` `completed`, Staff xác minh 1 món kèm `verificationNote` → chỉ món đó chuyển `Đã xác minh` kèm tên Staff & thời gian; Customer sửa lại món đó → tự quay về `Chưa xác minh`.
