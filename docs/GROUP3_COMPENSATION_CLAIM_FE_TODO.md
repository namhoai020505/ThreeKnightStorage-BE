# Group 3 — Bồi Thường Hàng Hóa (`Compensation Claim`) — FE ToDo

Tài liệu bàn giao API BE và danh sách công việc chi tiết cho FE theo **Nhóm 3 (`AC-3.1` – `AC-3.4`)**, phương án **3A** (luồng bồi thường **tách biệt hoàn toàn** khỏi `core.refunds` và `core.ticket_charge_proposals`) và **Phương án A** cho `G3-AUTH-01` (**`Business Operations Manager`** phê duyệt tài chính cuối & ghi nhận chi trả độc lập — tách biệt nhiệm vụ khỏi `Facility Manager` người đề xuất).

> **Nhánh BE:** `feat/be-compensation-claims`  
> **DB Migration:** **CẦN chạy `DB/Migration_Add_CompensationClaims.sql`** (idempotent, tạo 3 bảng `core.compensation_claims`, `core.compensation_claim_items`, `core.compensation_claim_evidences`; đã đồng bộ vào `DB/SelfStoragePRN222_SQLServer_CleanInstall.sql`).  
> **Liên quan:** Xem thêm [BUSINESS_OPERATIONS_MANAGER_AND_RBAC_FE_TODO.md](./BUSINESS_OPERATIONS_MANAGER_AND_RBAC_FE_TODO.md) (đồng bộ role `business_operations_manager` trên FE) và [GROUP4_STORED_ITEMS_HISTORY_AND_VERIFICATION_FE_TODO.md](./GROUP4_STORED_ITEMS_HISTORY_AND_VERIFICATION_FE_TODO.md).

> **2 điểm CHÍNH SÁCH vẫn đang MỞ — FE TUYỆT ĐỐI KHÔNG tự hardcode:**
> - **`G3-POLICY-01` (`[Q3.1]`):** Chưa chốt mức trần bồi thường, tỷ lệ khấu hao, hay quy tắc miễn trừ → **không** tự cộng `estimatedValue` / `requestedItemAmount` ghi đè `requestedAmount`, **không** tự tính `assessedAmount`, **không** tự tính `cashPayoutAmount = assessedAmount - offsetAmount` (chỉ có thể hiện số tham khảo phụ nếu người dùng tự bấm/nhập tay).
> - **`G3-LEGAL-01` (`[Q3.4]`):** Bản nháp Điều 6 chưa được PO/Pháp lý duyệt → **KHÔNG** tự chèn điều khoản pháp lý cuối cùng vào `FE/src/pages/ManagerAgreementDetailPage.jsx` (`Điều 6`, dòng 675–694) cho tới khi có phê duyệt chính thức.

---

## 1. Luồng trạng thái & Ma trận phân quyền (5 role)

```text
Customer gửi đơn + chứng cứ            -> submitted
Staff lập biên bản hiện trường         -> evidence_gathering
Manager lưu nháp đánh giá nguyên nhân  -> under_assessment
Manager chốt đề xuất chờ duyệt cuối    -> awaiting_final_approval
  ├─ (Nếu có offsetProposedAmount) Customer xác nhận đồng thuận -> offsetConsentStatus: consented | declined
  └─ Operations trả lại đánh giá lại   -> under_assessment
Operations duyệt cuối                  -> approved   (bắt buộc offset != pending_customer_consent)
Operations từ chối                     -> rejected   (bắt buộc lý do)
Operations ghi nhận chi trả 1 phần     -> partially_settled
Operations ghi nhận quyết toán xong    -> settled
Customer rút đơn (trước khi duyệt)     -> withdrawn
```

| Role (`code`) | Quyền trong luồng `Compensation Claim` |
| :--- | :--- |
| `storage_customer` | Tạo đơn (chỉ hợp đồng/ticket của mình), xem đơn của mình, thêm chứng cứ, **đồng ý/từ chối cấn trừ**, rút đơn trước khi duyệt cuối |
| `facility_staff` | Xem đơn thuộc cơ sở được gán, **lập biên bản hiện trường**, thêm chứng cứ *(bị chặn `403` khi assess/duyệt/chi)* |
| `facility_manager` | Xem đơn & audit trail thuộc cơ sở được gán, thêm chứng cứ, **xác minh nguyên nhân & nhập `assessedAmount` / `offsetProposedAmount` thủ công** *(bị chặn `403` khi duyệt cuối/chi trả — đảm bảo SoD)* |
| `business_operations_manager` | Xem toàn hệ thống & audit trail, **duyệt cuối / từ chối / trả lại đánh giá lại**, **ghi nhận chi trả thực tế & chứng từ** *(bị chặn tự duyệt nếu `assessedBy === userId`)* |
| `system_administrator` | **CHỈ ĐỌC** toàn hệ thống & audit trail để kiểm toán *(bị chặn `403` trên mọi mutation)* |

---

## 2. Hợp đồng API đầy đủ *(lưu ý `apiClient` đã gắn prefix `/api`)*

### 2.1. Danh sách Endpoints

| Nhóm | Method | Path chính | Alias | Quyền |
| :--- | :--- | :--- | :--- | :--- |
| **Customer** | `POST` | `/api/customer/compensation-claims` | `/api/v1/compensation-claims` | `storage_customer` |
| **Customer** | `GET` | `/api/customer/compensation-claims` | `/api/v1/compensation-claims` | `storage_customer` |
| **Customer** | `GET` | `/api/customer/compensation-claims/{id}` | `/api/v1/compensation-claims/{id}` | `storage_customer` |
| **Customer** | `POST` | `/api/customer/compensation-claims/{id}/evidences` | `/api/v1/compensation-claims/{id}/evidences` | `storage_customer` |
| **Customer** | `POST` | `/api/customer/compensation-claims/{id}/offset-consent` | `/api/v1/compensation-claims/{id}/offset-consent` | `storage_customer` |
| **Customer** | `POST` | `/api/customer/compensation-claims/{id}/withdraw` | `/api/v1/compensation-claims/{id}/withdraw` | `storage_customer` |
| **Staff** | `GET` | `/api/staff/compensation-claims` | `/api/v1/staff/compensation-claims` | `StaffOrManager` *(facility-scoped)* |
| **Staff** | `GET` | `/api/staff/compensation-claims/{id}` | `/api/v1/staff/compensation-claims/{id}` | `StaffOrManager` *(facility-scoped)* |
| **Staff** | `POST` | `/api/staff/compensation-claims/{id}/incident-report` | `/api/v1/staff/compensation-claims/{id}/incident-report` | `StaffOrManager` *(facility-scoped)* |
| **Staff** | `POST` | `/api/staff/compensation-claims/{id}/evidences` | `/api/v1/staff/compensation-claims/{id}/evidences` | `StaffOrManager` *(facility-scoped)* |
| **Manager** | `GET` | `/api/manager/facilities/{facilityId}/compensation-claims` | — | `FacilityManagerOnly` *(facility-scoped)* |
| **Manager** | `GET` | `/api/manager/compensation-claims/{id}` | — | `FacilityManagerOnly` *(facility-scoped)* |
| **Manager** | `GET` | `/api/manager/compensation-claims/{id}/audit` | — | `FacilityManagerOnly` *(facility-scoped)* |
| **Manager** | `POST` | `/api/manager/compensation-claims/{id}/evidences` | — | `FacilityManagerOnly` *(facility-scoped)* |
| **Manager** | `PUT` | `/api/manager/compensation-claims/{id}/assessment` | — | `FacilityManagerOnly` *(facility-scoped)* |
| **Operations** | `GET` | `/api/operations/compensation-claims` | `/api/v1/operations/compensation-claims` | `OperationsOnly` |
| **Operations** | `GET` | `/api/operations/compensation-claims/{id}` | `/api/v1/operations/compensation-claims/{id}` | `OperationsOnly` |
| **Operations** | `GET` | `/api/operations/compensation-claims/{id}/audit` | `/api/v1/operations/compensation-claims/{id}/audit` | `OperationsOnly` |
| **Operations** | `PUT` | `/api/operations/compensation-claims/{id}/final-decision` | `/api/v1/operations/compensation-claims/{id}/final-decision` | `OperationsOnly` |
| **Operations** | `POST` | `/api/operations/compensation-claims/{id}/payout` | `/api/v1/operations/compensation-claims/{id}/payout` | `OperationsOnly` |
| **Admin (Audit)** | `GET` | `/api/admin/compensation-claims` | — | `AdminOnly` *(read-only)* |
| **Admin (Audit)** | `GET` | `/api/admin/compensation-claims/{id}` | — | `AdminOnly` *(read-only)* |
| **Admin (Audit)** | `GET` | `/api/admin/compensation-claims/{id}/audit` | — | `AdminOnly` *(read-only)* |

- **Query lọc danh sách (`CompensationClaimQueryParameters`):** `facilityId`, `agreementId`, `ticketId`, `status`, `offsetConsentStatus`, `pageNumber` (mặc định `1`), `pageSize` (mặc định `20`, tối đa `100`).

### 2.2. Enum / Giá trị hợp lệ
- **`status`:** `submitted`, `evidence_gathering`, `under_assessment`, `awaiting_final_approval`, `escalated`, `approved`, `rejected`, `partially_settled`, `settled`, `withdrawn`.
- **`liabilityFinding`:** `under_investigation`, `facility_fault`, `shared_fault`, `customer_fault`, `third_party_or_external`, `inconclusive`.
- **`offsetConsentStatus`:** `none`, `pending_customer_consent`, `consented`, `declined`.
- **`documentType` (chứng cứ):** `incident_report`, `photo`, `video`, `receipt`, `purchase_invoice`, `inspection_record`, `offset_consent_proof`, `payout_proof`, `other`.
- **`decision` (duyệt cuối):** `approved`, `rejected`, `return_for_reassessment`.
- **Upload URL:** BE chỉ chấp nhận `http://`, `https://` hoặc đường dẫn tương đối bắt đầu bằng `/` *(chặn `//...`, `javascript:`, `data:`, `ftp://`)*. Dùng `mediaService.upload(file)` hiện có để lấy `objectUrl` trước khi gọi API claim.

### 2.3. Payload mẫu chính

#### A. Customer tạo claim (`POST /api/customer/compensation-claims` → `201 Created`)
```json
{
  "agreementId": 500,
  "ticketId": 700,
  "storageUnitId": null,
  "title": "Hư hỏng hàng hóa do dột mái kho F1-A01",
  "incidentDescription": "Sau cơn mưa tối qua nước chảy từ trần làm ướt thùng laptop.",
  "incidentOccurredAt": "2026-12-04T15:00:00Z",
  "requestedAmount": 12000000,
  "currency": "VND",
  "items": [
    {
      "storedItemId": 800,
      "quantityClaimed": 1,
      "damageDescription": "Ướt mainboard",
      "requestedItemAmount": 10000000
    },
    {
      "storedItemId": null,
      "itemName": "Hộp giày da chưa khai báo trước",
      "category": "personal",
      "quantityClaimed": 1,
      "damageDescription": "Mốc ẩm",
      "requestedItemAmount": 2000000
    }
  ],
  "evidences": [
    {
      "documentType": "photo",
      "title": "Ảnh trần kho bị dột",
      "fileName": "roof-leak.jpg",
      "mimeType": "image/jpeg",
      "objectUrl": "/uploads/claims/roof-leak.jpg",
      "fileSizeBytes": 245000,
      "description": "Chụp ngay khi mở cửa ô kho"
    }
  ]
}
```
> `requestedAmount` có thể truyền `null` nếu khách chưa định giá được; **không** bị chặn khi `storedItemId` ở trạng thái `unverified` hoặc vượt quá tiền thuê/cọc đã thanh toán.

#### B. Staff lập biên bản hiện trường (`POST /api/staff/compensation-claims/{id}/incident-report`)
```json
{
  "summary": "Xác nhận khớp nối ống thoát nước trần bị rò rỉ",
  "details": "Đã khóa van, kê cao thùng hàng và chụp 3 ảnh hiện trường.",
  "observedAt": "2026-12-05T01:30:00Z",
  "inspectionId": 600,
  "evidences": [
    {
      "documentType": "incident_report",
      "title": "Biên bản hiện trường số 01",
      "fileName": "bb-hien-truong-01.pdf",
      "mimeType": "application/pdf",
      "objectUrl": "/uploads/claims/bb-01.pdf",
      "fileSizeBytes": 92000
    }
  ]
}
```

#### C. Manager đánh giá & đề xuất thủ công (`PUT /api/manager/compensation-claims/{id}/assessment`)
```json
{
  "rootCauseSummary": "Khớp nối ống nước xuống cấp do chậm bảo trì định kỳ",
  "liabilityFinding": "facility_fault",
  "assessmentNotes": "Đối chiếu ảnh hiện trường và hóa đơn sửa chữa khách cung cấp",
  "assessedAmount": 9500000,
  "offsetProposedAmount": 900000,
  "offsetTargetInvoiceId": 900,
  "readyForFinalApproval": true,
  "proofDocumentUrl": null
}
```
> Nếu khách đã `consented` trước đó mà Manager sửa `assessedAmount`, `offsetProposedAmount` hoặc `offsetTargetInvoiceId`, BE **tự reset** đồng thuận về `pending_customer_consent` (`offsetAmount = null`) để khách xác nhận lại.

#### D. Customer phản hồi đồng thuận cấn trừ (`POST /api/customer/compensation-claims/{id}/offset-consent`)
```json
{
  "consent": true,
  "note": "Đồng ý cấn trừ 900.000đ vào hóa đơn INV-G3-900",
  "proofDocumentUrl": null,
  "evidence": {
    "documentType": "offset_consent_proof",
    "title": "Biên bản đồng thuận cấn trừ",
    "fileName": "offset-consent.pdf",
    "mimeType": "application/pdf",
    "objectUrl": "/uploads/claims/offset-consent.pdf",
    "fileSizeBytes": 110000
  }
}
```

#### E. Operations duyệt cuối (`PUT /api/operations/compensation-claims/{id}/final-decision`)
```json
{
  "decision": "approved",
  "note": "Đủ chứng từ hiện trường, đồng thuận cấn trừ hợp lệ."
}
```

#### F. Operations ghi nhận chi trả (`POST /api/operations/compensation-claims/{id}/payout`)
```json
{
  "cashPayoutAmount": 8600000,
  "payoutReference": "VCB-UNC-20261205-01",
  "paidAt": "2026-12-05T04:00:00Z",
  "proofDocumentUrl": null,
  "markAsSettled": true,
  "note": "Chuyển khoản bồi thường đợt duy nhất",
  "evidence": {
    "documentType": "payout_proof",
    "title": "Ủy nhiệm chi VCB",
    "fileName": "unc-01.pdf",
    "mimeType": "application/pdf",
    "objectUrl": "/uploads/payouts/unc-01.pdf",
    "fileSizeBytes": 150000
  }
}
```
> **Lưu ý sổ cái:** BE lưu tách bạch `offsetAmount` (đã đồng thuận) và `cashPayoutAmount` (cộng dồn nếu chi nhiều đợt), **không** ghi vào `core.refunds` và **chưa** tự động cập nhật `core.invoices.paid_amount`.

### 2.4. Bảng mã lỗi chính cần hiển thị trên UI

| Mã lỗi (`error.code`) | HTTP | Gợi ý hiển thị UI |
| :--- | :-: | :--- |
| `CompensationClaim.NotFound` | `404` | Không tìm thấy hồ sơ bồi thường. |
| `CompensationClaim.NotAssignedToFacility` | `403` | Bạn không có quyền truy cập hồ sơ của cơ sở này. |
| `CompensationClaim.SelfApprovalNotAllowed` | `403` | Người lập đánh giá không được tự duyệt tài chính cuối cùng. |
| `CompensationClaim.OffsetConsentPending` | `409` | Chưa thể duyệt cuối vì khách hàng chưa xác nhận đồng ý/từ chối đề xuất cấn trừ. |
| `CompensationClaim.OffsetConsentAlreadyRecorded` | `409` | Bạn đã phản hồi đồng thuận cấn trừ cho đề xuất hiện tại. |
| `CompensationClaim.InvalidStatusForAction` | `409` | Trạng thái hồ sơ hiện tại không cho phép thực hiện thao tác này. |
| `CompensationClaim.AssessedAmountRequiredForFinalQueue` | `422` | Vui lòng nhập mức đánh giá thủ công trước khi gửi duyệt cuối. |
| `CompensationClaim.OffsetExceedsAssessedAmount` | `422` | Số tiền đề xuất cấn trừ không được vượt quá mức đánh giá. |
| `CompensationClaim.DecisionNoteRequired` | `422` | Bắt buộc nhập lý do khi từ chối hoặc trả lại đánh giá lại. |
| `CompensationClaim.PayoutReferenceRequired` | `422` | Bắt buộc nhập mã giao dịch / số chứng từ khi số tiền chi > 0. |
| `CompensationClaim.PayoutProofRequired` | `422` | Bắt buộc đính kèm chứng từ chi trả / quyết toán. |
| `CompensationClaim.PayoutExceedsAssessedAmount` | `422` | Tổng tiền chi + cấn trừ đã đồng thuận không được vượt quá mức đánh giá đã duyệt. |
| `CompensationClaim.InvalidEvidenceUrl` | `422` | Đường dẫn tệp chứng cứ không hợp lệ. |

---

## 3. Checklist FE ToDo chi tiết

### A. Tầng API Client
- [ ] Tạo mới **`FE/src/api/compensationClaimService.js`** (dùng `apiClient` + tái sử dụng `FE/src/api/mediaService.js` để upload ảnh/PDF lấy `objectUrl`):
  - Nhóm Customer: `createClaim`, `getMyClaims`, `getMyClaimDetail`, `addCustomerEvidence`, `respondOffsetConsent`, `withdrawClaim`.
  - Nhóm Staff: `getStaffClaims`, `getStaffClaimDetail`, `recordIncidentReport`, `addStaffEvidence`.
  - Nhóm Manager: `getManagerFacilityClaims`, `getManagerClaimDetail`, `getManagerClaimAudit`, `addManagerEvidence`, `assessClaim`.
  - Nhóm Operations: `getOperationsClaims`, `getOperationsClaimDetail`, `getOperationsClaimAudit`, `decideFinalClaim`, `recordPayout`.
  - Nhóm Admin (audit): `getAdminClaimsAudit`, `getAdminClaimDetailAudit`, `getAdminClaimAuditTrail`.

### B. Cổng Khách hàng (`CustomerSupport.jsx`, `CustomerMyUnits.jsx`, `CustomerStoragePass.jsx` + trang mới `CustomerCompensationClaims.jsx`)
- [ ] Thêm mục/tab **Yêu cầu bồi thường** tách biệt rõ khỏi **Hoàn tiền / Cọc** (`Refunds`).
- [ ] **Form gửi claim:**
  - Chọn hợp đồng (`agreementId`), tùy chọn liên kết `ticketId` sự cố cùng hợp đồng.
  - Chọn danh sách đồ bị ảnh hưởng từ `stored_items` *(hiển thị badge rõ `Đã xác minh` / `Chưa xác minh`, **tuyệt đối KHÔNG disable/chặn món `unverified`**)* + cho phép thêm dòng đồ chưa khai báo trước (`storedItemId = null`, nhập `itemName`).
  - Upload chứng cứ (ảnh, video, hóa đơn mua hàng) qua `mediaService.uploadMultiple`.
  - Ô `requestedAmount` **nhập thủ công tùy chọn** *(để trống = gửi `null`, không tự cộng/áp trần)*.
- [ ] **Màn hình chi tiết claim:**
  - Hiển thị **4 con số tách bạch** (card riêng): *Số yêu cầu (`requestedAmount`)* · *Số đánh giá (`assessedAmount`)* · *Số cấn trừ đồng thuận (`offsetAmount` / `offsetProposedAmount`)* · *Số chi thực tế (`cashPayoutAmount`)*.
  - Nút bổ sung chứng cứ & nút rút đơn (`withdrawn`, chỉ bật trước khi duyệt cuối).
  - **Banner & modal Đồng thuận cấn trừ** khi `offsetConsentStatus === "pending_customer_consent"`: hiện rõ số tiền `offsetProposedAmount` và mã hóa đơn `offsetTargetInvoiceNo`, 2 nút **Đồng ý cấn trừ** / **Từ chối (nhận chuyển khoản)** kèm ghi chú & upload biên bản đồng thuận (tùy chọn).
  - Hiển thị thông tin chứng từ chi trả (`payoutReference`, `payoutPaidAt`, link tải `proofDocumentUrl`) khi `partially_settled` / `settled`.

### C. Cổng Staff (`StaffDashboard.jsx` / `StaffSupportTickets.jsx` + panel `StaffCompensationClaimsPanel.jsx`)
- [ ] Danh sách hồ sơ bồi thường của cơ sở được gán (lọc theo `status`).
- [ ] Nút **Lập / cập nhật biên bản hiện trường** (`summary`, `details`, `observedAt`, tùy chọn `inspectionId`, upload ảnh/PDF chứng cứ).
- [ ] **Không** hiển thị ô nhập `assessedAmount` hay nút duyệt/từ chối cho Staff.

### D. Cổng Facility Manager (`ManagerTicketsPage.jsx` + trang `ManagerCompensationClaims.jsx`)
- [ ] **Tách riêng** khỏi `ManagerRefundApprovals.jsx` (không gộp chung bảng hoàn tiền).
- [ ] Xem đầy đủ `items` *(có badge `hasUnverifiedItems` / `unverifiedItemsCount` để tham khảo, kèm viewer xem `storedItemsSnapshotJson` chụp lúc khách nộp đơn)*, `evidences`, biên bản Staff, và `auditTrail`.
- [ ] Form **Xác minh & Đánh giá thủ công:** nhập `rootCauseSummary`, chọn `liabilityFinding`, nhập `assessedAmount` thủ công, tùy chọn đề xuất `offsetProposedAmount` + chọn hóa đơn `offsetTargetInvoiceId` của khách.
  - 2 nút: **Lưu nháp (`readyForFinalApproval: false`)** và **Gửi Operations duyệt cuối (`readyForFinalApproval: true`)**.
  - Cảnh báo rõ khi sửa `assessedAmount`/`offsetProposedAmount` lúc khách đã `consented`: *"Thay đổi số tiền sẽ tự động đặt lại đồng thuận cấn trừ của khách."*
- [ ] **KHÔNG** hiển thị nút *Duyệt cuối / Từ chối / Chi trả* trên màn Facility Manager (Phương án A).

### E. Cổng Business Operations Manager (`OperationsCompensationClaims.jsx`)
- [ ] Danh sách toàn hệ thống (lọc theo `facilityId`, `status`, `offsetConsentStatus`).
- [ ] Khi `status === "awaiting_final_approval"`:
  - Nếu `offsetConsentStatus === "pending_customer_consent"`: disable nút **Phê duyệt** kèm cảnh báo chờ khách xác nhận đồng thuận cấn trừ.
  - 3 hành động: **Phê duyệt (`approved`)**, **Trả lại đánh giá lại (`return_for_reassessment`, bắt buộc lý do)**, **Từ chối (`rejected`, bắt buộc lý do)**.
- [ ] Khi `status === "approved"` hoặc `"partially_settled"`:
  - Form **Ghi nhận chi trả thực tế**: nhập `cashPayoutAmount` thủ công *(cho phép `0` nếu cấn trừ 100%)*, `payoutReference` *(bắt buộc nếu `> 0`)*, `paidAt`, upload chứng từ UNC (`payout_proof`), checkbox `markAsSettled` *(bỏ chọn nếu chi nhiều đợt)*.
  - Hiển thị ghi chú đối chiếu *(chỉ đọc)*: tổng đã chi + cấn trừ đồng thuận so với `assessedAmount`, nhắc rằng cấn trừ chưa tự động hạch toán vào `invoices.paid_amount`.

### F. Cổng System Administrator (`AdminAuditLog.jsx` / `AdminCompensationAudit.jsx`)
- [ ] Chế độ **CHỈ ĐỌC (read-only)**: xem danh sách, chi tiết 4 khoản tiền tách bạch, chứng từ, và timeline `auditTrail` đầy đủ *(không có nút sửa/duyệt/chi)*.

### G. Routing & Hợp đồng (`AppRoutes.jsx`, `useManagementShell.js`, `ManagerAgreementDetailPage.jsx`)
- [ ] Đăng ký route & sidebar tách rõ `OPERATIONS_ROLES` / `FACILITY_MANAGER_ROLES` / `ADMIN_ROLES` (theo `BUSINESS_OPERATIONS_MANAGER_AND_RBAC_FE_TODO.md`).
- [ ] **`ManagerAgreementDetailPage.jsx`:** giữ nguyên Điều 6 hiện tại cho tới khi PO/Pháp lý duyệt `G3-LEGAL-01`.

---

## 4. Checklist kiểm thử nhanh FE sau khi nối API
1. Customer gửi claim với **món `unverified` + món `claim_only`**, bỏ trống `requestedAmount` → tạo thành công `201`, `requestedAmount = null`, `hasUnverifiedItems = true`.
2. Customer gửi claim `requestedAmount = 50.000.000đ` (vượt tiền thuê/cọc) → không bị chặn; kiểm tra màn `Refunds` không xuất hiện bản ghi mới.
3. Staff lập biên bản hiện trường + ảnh → chuyển `evidence_gathering`; Staff không thấy form định giá.
4. Manager nhập `assessedAmount` thủ công + `offsetProposedAmount`, bấm gửi duyệt cuối → `awaiting_final_approval`; Manager không thấy nút duyệt cuối.
5. Khi `offsetConsentStatus = pending_customer_consent`, Operations bị chặn duyệt (`409`); sau khi Customer bấm **Đồng ý** (hoặc **Từ chối**), Operations bấm **Phê duyệt** thành công (`approved`).
6. Nếu Manager sửa `assessedAmount` sau khi Customer đã đồng ý → `offsetConsentStatus` tự quay về `pending_customer_consent`, `offsetAmount = null`.
7. Operations ghi nhận chi 2 đợt (`markAsSettled = false` → `partially_settled`, đợt 2 `markAsSettled = true` → `settled`) kèm ảnh UNC; thử nhập vượt `assessedAmount - offsetAmount` → báo `422 PayoutExceedsAssessedAmount`.
8. Admin mở màn audit → xem đủ 6+ dòng lịch sử UTF-8 tiếng Việt, không có nút thao tác ghi.

---

## 5. Trạng thái kiểm thử BE
- Đã chạy và pass **68/68** test mục tiêu (**0 warnings, 0 errors**): `CompensationClaimGroup3Tests`, `Phase2DomainAndSchemaTests` (`64` entity + `CK_compensation_claims_offset_requires_consent`), `StoredItemGroup4Tests`, `BusinessOperationsRoleSeparationTests`, `OperationsAuthorizationTests`.
