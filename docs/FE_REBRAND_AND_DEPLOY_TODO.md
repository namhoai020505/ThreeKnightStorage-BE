# FE Team ToDo: Chuyển sang `ThreeKnightStorage` (DB, BE & FE)

Tài liệu này hướng dẫn team FE cách **cập nhật Git, chạy lại Database mới, chạy lại Backend mới (`ThreeKnightStorage`)** và **danh sách các file phía FE cần chỉnh sửa** để tách hoàn toàn khỏi dự án cũ `SelfStorageSystem` / `G1 Storage`.

---

## 1. Tóm tắt những gì BE & DB đã đổi

- **Solution & 6 Project C#** đã được đổi tên hoàn toàn từ `SelfStorageSystem*` → `ThreeKnightStorage*`:
  - `BE/ThreeKnightStorage.sln`
  - `BE/ThreeKnightStorage/` (`ThreeKnightStorage.csproj`, `ThreeKnightStorage.dll`)
  - `BE/ThreeKnightStorage.Domain/`
  - `BE/ThreeKnightStorage.Contracts/`
  - `BE/ThreeKnightStorage.Application/`
  - `BE/ThreeKnightStorage.Infrastructure/` (`ThreeKnightStorageDbContext`)
  - `BE/ThreeKnightStorage.Tests/`
- **Docker & Branding BE:**
  - `Dockerfile` đã cập nhật sang `ThreeKnightStorage.csproj` và `dotnet ThreeKnightStorage.dll`.
  - Swagger UI, email template (`[Three Knight Storage]`, `Three Knight Storage Support Team`) và mặc định `MailSettings.SenderName` đã đổi sang **Three Knight Storage**.
- **Database chuẩn mới tên `ThreeKnightStorage`** (thay `SelfStoragePRN222`):
  - `DB/ThreeKnightStorage_SQLServer_CleanInstall.sql` (schema 64 bảng đầy đủ — đã gộp sẵn `pricing_configs`, `storage_categories` và các cột `custom_*`/`grid_*`).
  - `DB/ThreeKnightStorage_SQLServer_Full.sql`.
  - `DB/Setup_Deploy_Seed_V2.sql` (giá thuê thực tế `420,000đ – 4,500,000đ/tháng`, `250,000đ/m²`, `LATE_FEE_DAILY_DEFAULT = 50,000đ/ngày`, 8 tài khoản test + tài khoản `overdue@gmail.com` có 2 hợp đồng quá hạn).
  - `DB/Setup_Deploy_Seed.sql` (vẫn giữ bản V1 giá test `1,000đ – 2,000đ` cho test PayOS nhanh, đã đổi `USE [ThreeKnightStorage];`).
  - Đã xóa 18 file seed/reset cũ thừa trong `DB/` và giữ nguyên 12 file `Migration_*.sql`.
- **Không có Breaking Change ở API:** Toàn bộ REST routes (`/api/v1/...`), JSON DTO fields, cổng local (`http://localhost:51283`) và SignalR hub (`/hubs/notifications`) **giữ nguyên 100%**.

---

## 2. Cập nhật tên GitHub & Git Remote (nếu repo đã được đổi tên)

Sau khi đổi tên repo trên GitHub thành `ThreeKnightStorage-BE` và `ThreeKnightStorage-FE`, mỗi thành viên chạy lệnh sau trên máy local để cập nhật remote:

```bash
# Trong thư mục repo BE
git remote set-url origin https://github.com/namhoai020505/ThreeKnightStorage-BE.git
git fetch origin

# Trong thư mục repo FE
git remote set-url origin https://github.com/namhoai020505/ThreeKnightStorage-FE.git
git fetch origin
```

---

## 3. Hướng dẫn chạy lại Database (`ThreeKnightStorage`)

### Cách A: Chạy trên máy Local (`(localdb)\MSSQLLocalDB` hoặc SQL Server Express)

Chạy lần lượt **2 file** trong SSMS (hoặc dùng `sqlcmd` với `-f 65001`):

1. **`DB/ThreeKnightStorage_SQLServer_CleanInstall.sql`**
   - Tự tạo mới database `ThreeKnightStorage` với đủ 64 bảng, 5 sequences, 35 triggers, 3 stored procedures.
   - Thông báo thành công: `ThreeKnightStorage installation completed successfully and passed validation.`
2. **`DB/Setup_Deploy_Seed_V2.sql`** *(hoặc `DB/Setup_Deploy_Seed.sql` nếu muốn test PayOS giá 1k–2k)*
   - Thông báo thành công: `THIẾT LẬP DATABASE V2 (GIÁ THỰC TẾ + DATA TEST QUÁ HẠN) THÀNH CÔNG!`

Lệnh `sqlcmd` nhanh (PowerShell trên Windows):
```powershell
sqlcmd -S "(localdb)\MSSQLLocalDB" -E -f 65001 -b -i "DB\ThreeKnightStorage_SQLServer_CleanInstall.sql"
sqlcmd -S "(localdb)\MSSQLLocalDB" -E -f 65001 -b -i "DB\Setup_Deploy_Seed_V2.sql"
```

### Cách B: Chạy trên Somee.com Free (Database tên `ThreeKnightStorage`)

1. Kết nối SSMS tới `<TenServer>.mssql.somee.com` bằng SQL Server Authentication.
2. Mở `DB/ThreeKnightStorage_SQLServer_CleanInstall.sql`:
   - **Xóa/comment dòng 32–52** (`USE [master]`, `ALTER/DROP/CREATE DATABASE`, `THROW 51000`) vì Somee không cấp quyền `sysadmin`.
   - Bấm **Execute** trên đúng DB `ThreeKnightStorage` (dòng check `DB_NAME() <> N'ThreeKnightStorage'` cuối file sẽ **tự pass**).
3. Mở `DB/Setup_Deploy_Seed_V2.sql` → bấm **Execute** (đã dùng sẵn `USE [ThreeKnightStorage];`).

---

## 4. Hướng dẫn chạy lại Backend mới (`ThreeKnightStorage`)

### 4.1. Chạy Local
1. Kéo code mới nhất từ nhánh BE (`git pull`).
2. Vì thư mục project đã đổi từ `BE/SelfStorageSystem/` sang **`BE/ThreeKnightStorage/`**, hãy đảm bảo file local (gitignored) **`BE/ThreeKnightStorage/appsettings.json`** tồn tại và cập nhật các giá trị sau:
   - `ConnectionStrings.DefaultConnection`: đổi `Database=SelfStoragePRN222` → **`Database=ThreeKnightStorage`**
   - `JwtSettings.Issuer`: **`ThreeKnightStorage`**
   - `JwtSettings.Audience`: **`ThreeKnightStorage.Api`**
   - `MailSettings.SenderName`: **`Three Knight Storage`**
   - Giữ nguyên các API key thật của bạn (`GeminiSettings.ApiKey`, `MailSettings.Password`, `PaymentSettings.PayOs`, `GoogleAuthSettings.ClientId`).
3. Xóa cache `bin/` & `obj/` cũ nếu IDE báo đỏ, sau đó build & chạy:
   ```powershell
   dotnet build BE\ThreeKnightStorage.sln
   dotnet run --project BE\ThreeKnightStorage\ThreeKnightStorage.csproj
   ```
4. Kiểm tra Swagger tại `http://localhost:51283/swagger` hoặc API `http://localhost:51283/api/v1/facilities` (phải trả về `totalCount: 2`: `HCM-TD` & `HN-CG`).

### 4.2. Deploy BE trên Render.com
- Đặt **Service Name** mới không trùng bản cũ (ví dụ `threeknightstorage-be` → URL `https://threeknightstorage-be.onrender.com`).
- **Runtime:** `Docker` (`Root Directory` để trống).
- **Region:** Chọn **vùng Mỹ** (`Virginia (US East)` / `Ohio (US East)` / `Oregon (US West)`) nếu DB đặt trên Somee (Mỹ) để giảm độ trễ SQL.
- **Environment Variables quan trọng:**
  - `ConnectionStrings__DefaultConnection`: chuỗi Somee có thêm `;TrustServerCertificate=True;MultipleActiveResultSets=True;Connection Timeout=30;`
  - `JwtSettings__Secret` (≥ 32 ký tự), `JwtSettings__Issuer=ThreeKnightStorage`, `JwtSettings__Audience=ThreeKnightStorage.Api`
  - `PIN_PROTECTION_KEY` (chuỗi bí mật ≥ 32 ký tự — **bắt buộc** khi `ASPNETCORE_ENVIRONMENT=Production` để mã hóa mã PIN cửa kho lúc check-in)
  - `CorsSettings__AllowedOrigins__0=https://<ten-fe>.vercel.app` (và `__1=http://localhost:5174` nếu cần)
  - `PaymentSettings__PayOs__ReturnUrl` & `CancelUrl`: `https://<ten-fe>.vercel.app/checkout`
  - `GoogleAuthSettings__ClientId`, `GeminiSettings__ApiKey`, `MailSettings__*`

---

## 5. Checklist các file FE cần sửa

### Mục BẮT BUỘC (tránh gọi nhầm server Render cũ `selfstoragesystem-be.onrender.com`)

- [ ] **`FE/src/config/appConfig.js` (dòng 13):**
  Đổi URL fallback production từ link Render cũ sang link Render mới của `ThreeKnightStorage`:
  ```js
  const defaultApiBaseUrl = isLocalHost
    ? "http://localhost:51283/api"
    : "https://threeknightstorage-be.onrender.com/api"; // <-- thay đúng URL Render mới của bạn
  ```
- [ ] **`FE/.env` (máy local của từng dev):**
  - Đổi `VITE_APP_NAME=G1 SelfStorage` (dòng 12) → `VITE_APP_NAME=Three Knight`
  - Đảm bảo `VITE_API_URL=http://localhost:51283/api` (hoặc URL Render mới khi test online)
  - Khuyên đặt `VITE_API_TIMEOUT_MS=60000` (hoặc `30000` ở local) để đủ thời gian cho AI Chatbot & Render cold-start.
- [ ] **Vercel Project Settings (khi deploy FE):**
  - **Project Name:** đổi sang `threeknightstorage` (URL mới: `https://threeknightstorage.vercel.app`)
  - **Root Directory:** bắt buộc đặt là **`FE`**
  - **Environment Variables trên Vercel:**
    - `VITE_API_URL` = `https://<ten-be-moi>.onrender.com/api` *(phải kết thúc bằng `/api`; SignalR sẽ tự bỏ `/api` để nối `/hubs/notifications`)*
    - `VITE_API_TIMEOUT_MS` = `60000` *(chịu được cold-start 30–50s của Render Free)*
    - `VITE_APP_NAME` = `Three Knight`
    - `VITE_DEFAULT_CURRENCY` = `VND`
    - `VITE_GOOGLE_CLIENT_ID` = *(khớp với `GoogleAuthSettings__ClientId` trên Render)*
  - *(Nếu muốn bản deploy có bản AI Kỵ sĩ hỗ trợ mới nhất, nhớ merge nhánh `feat/fe-ai-customer-support` vào `main` trước khi deploy.)*
- [ ] **Cập nhật dịch vụ bên thứ 3 sau khi có domain mới:**
  - **Google Cloud Console:** thêm `https://<ten-fe>.vercel.app` vào **Authorized JavaScript origins** của OAuth Client ID.
  - **PayOS Dashboard:** cập nhật Webhook URL thành `https://<ten-be-moi>.onrender.com/api/v1/webhooks/payos`.

### Mục NÊN DỌN để sạch thương hiệu (không ảnh hưởng runtime)

- [ ] **`FE/src/pages/ManagerFacilityUsersPage.jsx` (dòng 646):**
  Đổi placeholder email:
  `VD: staff.name@selfstorage.vn` → `VD: staff.name@threeknightstorage.vn`
- [ ] **`FE/package.json` (dòng 2):**
  Đổi `"name": "vaultspace-fe"` → `"name": "three-knight-storage-fe"`
- [ ] **`FE/AGENTS.md` (dòng 4–6) & `FE/design.json` (dòng 4, 318, 332):**
  Đổi các tiêu đề tài liệu cũ `SelfstorageSystem-FE` / `VaultSpace / G1 SelfStorage` → `ThreeKnightStorage-FE` / `Three Knight Storage`.

> **Lưu ý:** Các cụm từ tiếng Anh `"Smart Self-Storage"`, `"self-storage"` trên giao diện FE là tên **ngành nghề** ("kho tự quản"), không phải tên dự án cũ — không cần xóa.

---

## 6. Tài khoản test nhanh sau khi chạy `Setup_Deploy_Seed_V2.sql`

Tất cả tài khoản test dưới đây đều dùng chung mật khẩu **`1`**:

| Vai trò | Email | Ghi chú |
|---|---|---|
| System Admin | `admin@gmail.com` | Toàn quyền hệ thống |
| Business Operations Manager | `operations@gmail.com` | Quản lý giá, phí, chính sách, khuyến mãi |
| Facility Manager (Thủ Đức) | `manager@gmail.com` | Cơ sở `HCM-TD` |
| Facility Manager (Cầu Giấy) | `manager1@gmail.com` | Cơ sở `HN-CG` |
| Facility Staff (Thủ Đức) | `staff@gmail.com` | Đã check-in ca trực hôm nay |
| Facility Staff (Cầu Giấy) | `staff1@gmail.com` | Đã check-in ca trực hôm nay |
| Customer (Sạch) | `customer@gmail.com` | Test đặt kho mới, thanh toán, chuyển kho |
| Customer (Quá hạn) | `overdue@gmail.com` | Có sẵn 2 hợp đồng quá hạn (`AGR-HCM-OVERDUE-01` trễ 5 ngày `overdue` & `AGR-HCM-OVERDUE-02` trễ 35 ngày `defaulted`, PIN bị `suspended`) |
