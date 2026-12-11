# Three Knight Storage - Backend & Database

Dự án Hệ thống Quản lý và Cho thuê Kho Lưu Trữ Tự Phục Vụ **Three Knight Storage** được phát triển theo kiến trúc **Clean Architecture** sử dụng **ASP.NET Core 8 Web API** và **SQL Server**.

---

## 📁 Cấu trúc Thư mục Repository

```text
.
├── BE/                                    # Mã nguồn Backend (.NET 8 Clean Architecture)
│   ├── ThreeKnightStorage.sln              # Solution chính của hệ thống
│   ├── ThreeKnightStorage/                 # Web API Project (Controllers, Middlewares, Program.cs)
│   │   ├── Controllers/                   # RESTful API Endpoints (AuthController, v.v.)
│   │   ├── Middlewares/                   # SecurityHeadersMiddleware, Rate Limiter
│   │   ├── appsettings.json               # Cấu hình hệ thống (Template/Safe config)
│   │   ├── appsettings.Local.json         # (Git-ignored) Cấu hình bí mật cá nhân chạy local
│   │   └── appsettings.example.json       # File mẫu tham khảo cấu hình
│   ├── ThreeKnightStorage.Application/     # Tầng Application (Interfaces, DTOs, Settings)
│   ├── ThreeKnightStorage.Contracts/       # Tầng Contracts (Request, Response, Common ApiResponse)
│   ├── ThreeKnightStorage.Domain/          # Tầng Domain (Entities, Constants, Enums)
│   ├── ThreeKnightStorage.Infrastructure/  # Tầng Infrastructure (EF Core, Services, Email, Auth)
│   └── ThreeKnightStorage.Tests/           # Dự án Unit Test kiểm thử hệ thống (xUnit)
├── DB/                                    # Cơ sở dữ liệu SQL Server
│   ├── ThreeKnightStorage_SQLServer_CleanInstall.sql  # Khởi tạo schema đầy đủ (64 bảng, triggers, procs)
│   ├── Setup_Deploy_Seed_V2.sql           # Nạp dữ liệu mẫu V2 (giá thực tế + case quá hạn)
│   ├── Setup_Deploy_Seed.sql              # Nạp dữ liệu mẫu V1 (giá test PayOS 1k–2k)
│   └── Migration_*.sql                    # Các script nâng cấp schema không mất dữ liệu
└── README.md                              # Tài liệu hướng dẫn tổng quan dự án
```

---

## 🚀 Tính năng Cốt lõi & Cơ chế Bảo mật

### 1. Xác thực & Phân quyền (Authentication & Authorization)
- **JWT Bearer Token**: Đăng nhập trả về Access Token bảo mật kèm thông tin người dùng và phân quyền (`storage_customer`, `admin`, `manager`, `staff`).
- **Google OAuth 2.0**: Hỗ trợ đăng nhập / đăng ký trực tiếp bằng tài khoản Google (`POST /api/auth/google-login`) thông qua Google ID Token.
- **Xác thực OTP qua Gmail**:
  - Đăng ký tài khoản mới tự động sinh mã OTP ngẫu nhiên gửi về hòm thư Gmail của khách hàng.
  - Hỗ trợ gửi lại OTP (`POST /api/auth/resend-otp`).
  - Kích hoạt tài khoản an toàn sau khi xác thực OTP thành công (`POST /api/auth/verify-otp`).

### 2. Cơ chế Chống Spam & Brute-Force (Anti-Spam & Rate Limiting)
- **Cooldown gửi lại OTP**: Giới hạn tối thiểu 60 giây giữa các lần yêu cầu gửi mã mới.
- **Giới hạn số lần yêu cầu theo giờ**: Tối đa 5 lần yêu cầu OTP trong vòng 1 giờ cho mỗi địa chỉ email.
- **Chống tấn công dò mã (Brute-Force Protection)**:
  - Cho phép tối đa 5 lần nhập sai mã OTP liên tiếp.
  - Sau 5 lần nhập sai: Mã OTP lập tức bị hủy và tính năng xác thực bị khóa tạm thời trong 15 phút.
- **ASP.NET Core Rate Limiting Middleware**:
  - Global Rate Limiter: Tối đa 100 requests/phút theo IP cho toàn bộ hệ thống API.
  - Auth Strict Limiter: Tối đa 10 requests/phút theo IP riêng cho các endpoint xác thực (`/api/auth/*`).
  - Trả về mã lỗi HTTP `429 Too Many Requests` với format chuẩn `ApiResponse.Fail(...)`.

### 3. Tiêu chuẩn An toàn Thông tin (Information Disclosure Hardening)
- **Bảo vệ Secret Keys**: File `appsettings.json` được đưa vào `.gitignore` để tránh rò rỉ thông tin nhạy cảm lên GitHub.
- **Chống rò rỉ mã lỗi 500**: Các ngoại lệ nội bộ của hệ thống (SQL, SMTP) chỉ ghi log tại máy chủ; client chỉ nhận thông báo thân thiện chuẩn hóa, không lộ chuỗi kết nối hay chi tiết CSDL.
- **Chống dò quét tài khoản (User Enumeration)**: Đồng nhất mã lỗi `401 Unauthorized` cho cả trường hợp sai email lẫn sai mật khẩu khi đăng nhập.
- **Security Response Headers**: Tích hợp middleware tự động bổ sung `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `X-XSS-Protection: 1; mode=block`, `Referrer-Policy: strict-origin-when-cross-origin` và ẩn server banner `Server: Kestrel`.
- **Vô hiệu hóa Cache nhạy cảm**: Header `Cache-Control: no-store` cho các endpoint xác thực, chống lộ token tại proxy/trình duyệt.

---

## 🗄️ Cài đặt Cơ sở Dữ liệu (Database Setup)

Các file SQL chính trong thư mục `DB/`:
- Schema gốc (64 bảng, 5 sequences, 35 triggers, 3 stored procedures): **[`DB/ThreeKnightStorage_SQLServer_CleanInstall.sql`](DB/ThreeKnightStorage_SQLServer_CleanInstall.sql)**
- Dữ liệu mẫu thực tế + test quá hạn: **[`DB/Setup_Deploy_Seed_V2.sql`](DB/Setup_Deploy_Seed_V2.sql)**

### Cách cài đặt:
- **Cách 1 (SSMS):** Chạy `DB/ThreeKnightStorage_SQLServer_CleanInstall.sql`, sau đó chạy `DB/Setup_Deploy_Seed_V2.sql`.
- **Cách 2 (`sqlcmd`):**
  ```powershell
  sqlcmd -S "(localdb)\MSSQLLocalDB" -E -f 65001 -b -i "DB\ThreeKnightStorage_SQLServer_CleanInstall.sql"
  sqlcmd -S "(localdb)\MSSQLLocalDB" -E -f 65001 -b -i "DB\Setup_Deploy_Seed_V2.sql"
  ```

---

## 💻 Hướng dẫn Chạy Backend (.NET 8)

### 1. Yêu cầu hệ thống
- [.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- [SQL Server](https://www.microsoft.com/sql-server) (2019 hoặc mới hơn)

### 2. Cấu hình
Mở file `BE/ThreeKnightStorage/appsettings.json`:
```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Server=localhost;Database=ThreeKnightStorage;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=true"
  },
  "JwtSettings": {
    "Issuer": "ThreeKnightStorage",
    "Audience": "ThreeKnightStorage.Api",
    "Secret": "SuperSecretKeyWithAtLeast32CharsLength123456789!",
    "AccessTokenMinutes": 60,
    "RefreshTokenDays": 7
  },
  "MailSettings": {
    "Host": "smtp.gmail.com",
    "Port": 465,
    "SenderEmail": "your-email@gmail.com",
    "SenderName": "Three Knight Storage",
    "Username": "your-email@gmail.com",
    "Password": "your-gmail-16-digit-app-password",
    "EnableSsl": true
  },
  "GoogleAuthSettings": {
    "ClientId": "YOUR_GOOGLE_CLIENT_ID.apps.googleusercontent.com",
    "ClientSecret": "YOUR_GOOGLE_CLIENT_SECRET"
  }
}
```

### 3. Khởi chạy ứng dụng
Di chuyển vào thư mục backend và chạy lệnh:
```powershell
cd BE
dotnet restore
dotnet build
dotnet run --project ThreeKnightStorage
```

- Truy cập Swagger API Documentation: `http://localhost:51283/swagger` (hoặc cổng HTTPS tương ứng được cấu hình).

### 4. Chạy Unit Tests
```powershell
dotnet test ThreeKnightStorage.sln
```
*Tất cả 6/6 tests tự động kiểm thử toàn bộ luồng Cooldown, Hourly Limit, Lockout và Countdown số lần thử sai đều đạt 100% Passed.*
