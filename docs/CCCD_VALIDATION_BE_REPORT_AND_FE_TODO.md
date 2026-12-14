# Báo cáo cập nhật Validation CCCD 12 số (BE) & Hướng dẫn đồng bộ cho FE

> **Phạm vi:** BE đã áp dụng kiểm tra chặt cấu trúc CCCD 12 chữ số theo **Nghị định 137/2015/NĐ-CP** và **Thông tư 07/2016/TT-BCA** (`[XXX][Y][ZZ][NNNNNN]`).
> **Lưu ý:** Tài liệu này hướng dẫn FE cập nhật validation phía client cho khớp 100% với BE — hiện **chưa sửa code bên repo FE**.

---

## 1. Quy tắc định dạng CCCD đã áp dụng ở Backend

Cấu trúc chuẩn 12 chữ số: **`[XXX][Y][ZZ][NNNNNN]`**

| Thành phần | Vị trí (index) | Quy tắc kiểm tra ở BE | Ví dụ hợp lệ / không hợp lệ |
|---|---|---|---|
| **Độ dài & ký tự** | `0..11` | Bắt buộc đúng **12 chữ số** (`^\d{12}$`). Không chấp nhận CMND 9 số cũ, chữ cái, dấu cách hoặc ký tự đặc biệt. | ✅ `079200123456` / ❌ `079123456`, `07920012345a` |
| **Mã tỉnh/thành (`XXX`)** | `0..2` | Phải thuộc **danh sách 63 mã tỉnh/thành Việt Nam hợp lệ** (`001`–`096`, loại trừ các mã trống không cấp cho tỉnh nào như `000`, `003`, `005`, `028`, `029`, `050`, `078`, `097`...). | ✅ `001` (Hà Nội), `079` (TP.HCM) / ❌ `000`, `003`, `097` |
| **Mã thế kỷ & giới tính (`Y`) + 2 số cuối năm sinh (`ZZ`)** | `3` và `4..5` | `Y` là chữ số `0..9` (Nam = chẵn, Nữ = lẻ):<br>• `0, 1`: Thế kỷ 20 (`1900–1999`)<br>• `2, 3`: Thế kỷ 21 (`2000–2099`)<br>• `4, 5`: Thế kỷ 22 (`2100–2199`)<br>• `6, 7`: Thế kỷ 23 (`2200–2299`)<br>• `8, 9`: Thế kỷ 24 (`2300–2399`)<br>Công thức năm sinh: `birthYear = 1900 + Math.floor(Y / 2) * 100 + ZZ`.<br>Bắt buộc `1900 <= birthYear <= năm hiện tại` (không cho phép năm sinh ở tương lai). | ✅ `079204123456` (Nam, sinh 2004) / ❌ `079299123456` (năm 2099), `079400123456` (năm 2100) |
| **6 số ngẫu nhiên cuối (`NNNNNN`)** | `6..11` | Từ `000001` đến `999999` (cho phép nhập tự do, **chỉ cấm `000000`** vì không có thuật toán checksum cho 6 số này). | ✅ `000001`..`999999` / ❌ `000000` |

> **Mở rộng tương lai (đã sẵn sàng ở BE):** `VietnamCccdValidator.TryValidate` đã hỗ trợ thêm tham số tùy chọn `expectedGender` và `expectedDateOfBirth`. Nếu sau này form có thêm trường Giới tính / Ngày sinh, chỉ cần truyền thêm vào là đối chiếu chéo tự động.

---

## 2. Những API Backend đã thay đổi

| Endpoint | Hành vi mới | HTTP Status & ErrorCode khi sai |
|---|---|---|
| `POST /api/v1/auth/register` | Validate chặt `identityNumber` theo cấu trúc 12 số qua `RegisterRequest` (`[RegularExpression]`), `RegisterRequestValidator` (FluentValidation) và `AuthService.RegisterAsync`. | `422 Unprocessable Entity`<br>• FluentValidation: `errorCode: "Validation.Failed"`, kèm thông báo lỗi tiếng Việt cụ thể ở `errors.identityNumber`.<br>• Service guard: `errorCode: "Auth.InvalidIdentityNumberFormat"`. |
| `PUT /api/v1/profile` (và `PUT /api/v1/auth/profile`) | • Nếu tài khoản **chưa có CCCD** (VD: đăng nhập Google lần đầu bổ sung CCCD): bắt buộc đúng cấu trúc 12 số.<br>• Nếu tài khoản **đã khóa CCCD**: vẫn ưu tiên giữ nguyên rule cũ (`Profile.IdentityNumberLocked` nếu cố đổi sang số khác; cho phép giữ nguyên số cũ khi sửa Họ tên/SĐT). | `422 Unprocessable Entity`<br>• Sai định dạng lần đầu nhập: `errorCode: "Auth.InvalidIdentityNumberFormat"`<br>• Cố sửa CCCD đã khóa: `errorCode: "Profile.IdentityNumberLocked"` |

### Chi tiết các file BE đã cập nhật
- `BE/ThreeKnightStorage.Domain/Constants/VietnamCccdConstants.cs` (63 mã tỉnh/thành + hằng số cấu trúc)
- `BE/ThreeKnightStorage.Domain/Common/VietnamCccdValidator.cs` (bộ kiểm tra chuẩn dùng chung)
- `BE/ThreeKnightStorage.Domain/Errors/AuthErrors.cs` (`Auth.InvalidIdentityNumberFormat`)
- `BE/ThreeKnightStorage.Contracts/Auth/RegisterRequest.cs`
- `BE/ThreeKnightStorage.Application/Validators/AuthValidators.cs`
- `BE/ThreeKnightStorage.Infrastructure/Services/AuthService.cs`
- `BE/ThreeKnightStorage.Infrastructure/Services/AiSupportKnowledgeProvider.cs`
- `BE/ThreeKnightStorage.Tests/VietnamCccdValidationTests.cs`

---

## 3. Hướng dẫn triển khai cho Frontend (FE ToDo)

### Bước 1 — Tạo file tiện ích dùng chung `FE/src/utils/cccdValidator.js`

FE có thể copy nguyên đoạn helper sau (khớp 100% logic & danh sách 63 tỉnh/thành của BE):

```javascript
// FE/src/utils/cccdValidator.js
// Quy tắc Nghị định 137/2015/NĐ-CP & Thông tư 07/2016/TT-BCA: [XXX][Y][ZZ][NNNNNN]

export const VIETNAM_CCCD_PROVINCE_CODES = Object.freeze({
  "001": "Hà Nội",
  "002": "Hà Giang",
  "004": "Cao Bằng",
  "006": "Bắc Kạn",
  "008": "Tuyên Quang",
  "010": "Lào Cai",
  "011": "Điện Biên",
  "012": "Lai Châu",
  "014": "Sơn La",
  "015": "Yên Bái",
  "017": "Hòa Bình",
  "019": "Thái Nguyên",
  "020": "Lạng Sơn",
  "022": "Quảng Ninh",
  "024": "Bắc Giang",
  "025": "Phú Thọ",
  "026": "Vĩnh Phúc",
  "027": "Bắc Ninh",
  "030": "Hải Dương",
  "031": "Hải Phòng",
  "033": "Hưng Yên",
  "034": "Thái Bình",
  "035": "Hà Nam",
  "036": "Nam Định",
  "037": "Ninh Bình",
  "038": "Thanh Hóa",
  "040": "Nghệ An",
  "042": "Hà Tĩnh",
  "044": "Quảng Bình",
  "045": "Quảng Trị",
  "046": "Thừa Thiên Huế",
  "048": "Đà Nẵng",
  "049": "Quảng Nam",
  "051": "Quảng Ngãi",
  "052": "Bình Định",
  "054": "Phú Yên",
  "056": "Khánh Hòa",
  "058": "Ninh Thuận",
  "060": "Bình Thuận",
  "062": "Kon Tum",
  "064": "Gia Lai",
  "066": "Đắk Lắk",
  "067": "Đắk Nông",
  "068": "Lâm Đồng",
  "070": "Bình Phước",
  "072": "Tây Ninh",
  "074": "Bình Dương",
  "075": "Đồng Nai",
  "077": "Bà Rịa - Vũng Tàu",
  "079": "TP. Hồ Chí Minh",
  "080": "Long An",
  "082": "Tiền Giang",
  "083": "Bến Tre",
  "084": "Trà Vinh",
  "086": "Vĩnh Long",
  "087": "Đồng Tháp",
  "089": "An Giang",
  "091": "Kiên Giang",
  "092": "Cần Thơ",
  "093": "Hậu Giang",
  "094": "Sóc Trăng",
  "095": "Bạc Liêu",
  "096": "Cà Mau",
});

/**
 * Kiểm tra định dạng CCCD 12 chữ số Việt Nam.
 * @param {string} rawCccd
 * @param {{ isVi?: boolean, expectedGender?: "male"|"female", expectedBirthYear?: number }} [options]
 * @returns {{ valid: boolean, message: string, provinceCode?: string, provinceName?: string, gender?: "male"|"female", birthYear?: number }}
 */
export function validateVietnamCccd(rawCccd, options = {}) {
  const { isVi = true, expectedGender, expectedBirthYear } = options;
  const cccd = String(rawCccd || "").trim();

  if (!cccd) {
    return {
      valid: false,
      message: isVi
        ? "Vui lòng nhập số CCCD (gồm đúng 12 chữ số)."
        : "Please enter your 12-digit Citizen ID (CCCD).",
    };
  }

  if (!/^\d{12}$/.test(cccd)) {
    return {
      valid: false,
      message: isVi
        ? "Số CCCD phải gồm đúng 12 chữ số (0–9)."
        : "Citizen ID (CCCD) must be exactly 12 digits (0–9).",
    };
  }

  const provinceCode = cccd.slice(0, 3);
  const provinceName = VIETNAM_CCCD_PROVINCE_CODES[provinceCode];
  if (!provinceName) {
    return {
      valid: false,
      message: isVi
        ? `Mã tỉnh/thành phố '${provinceCode}' (3 số đầu) không thuộc 63 tỉnh/thành Việt Nam hợp lệ.`
        : `Province code '${provinceCode}' (first 3 digits) is not a valid Vietnam province code.`,
    };
  }

  const yDigit = Number(cccd[3]);
  const zz = Number(cccd.slice(4, 6));
  const centuryOffset = Math.floor(yDigit / 2);
  const birthYear = 1900 + centuryOffset * 100 + zz;
  const gender = yDigit % 2 === 0 ? "male" : "female";
  const currentYear = new Date().getFullYear();

  if (birthYear < 1900 || birthYear > currentYear) {
    return {
      valid: false,
      message: isVi
        ? `Mã thế kỷ/giới tính và năm sinh (vị trí 4–6, suy ra năm ${birthYear}) không hợp lệ.`
        : `Century/gender and birth year digits (derived year ${birthYear}) are invalid.`,
    };
  }

  if (expectedGender && expectedGender !== gender) {
    return {
      valid: false,
      message: isVi
        ? "Chữ số thứ 4 của CCCD không khớp giới tính (Nam số chẵn, Nữ số lẻ)."
        : "The 4th digit of CCCD does not match the selected gender.",
    };
  }

  if (expectedBirthYear && expectedBirthYear !== birthYear) {
    return {
      valid: false,
      message: isVi
        ? `Năm sinh trên CCCD (${birthYear}) không khớp năm sinh đã nhập (${expectedBirthYear}).`
        : `Birth year in CCCD (${birthYear}) does not match entered year (${expectedBirthYear}).`,
    };
  }

  const randomSuffix = cccd.slice(6, 12);
  if (randomSuffix === "000000") {
    return {
      valid: false,
      message: isVi
        ? "6 chữ số cuối của CCCD không được là 000000."
        : "The last 6 digits of CCCD cannot be 000000.",
    };
  }

  return {
    valid: true,
    message: "",
    provinceCode,
    provinceName,
    gender,
    birthYear,
  };
}
```

---

### Bước 2 — Các vị trí FE cần cập nhật

1. **Form Đăng ký (`FE/src/hooks/useRegister.js` & `FE/src/pages/AuthScene.jsx`):**
   - Thay regex cũ `/^\d{9,12}$/` (nếu có) bằng `validateVietnamCccd(identityNumber, { isVi })`.
   - Ô `<input name="identityNumber">`: đặt `maxLength={12}`, `inputMode="numeric"`, giữ filter chỉ cho nhập số `value.replace(/\D/g, "").slice(0, 12)`.
   - Cập nhật placeholder / helper text từ *"9–12 chữ số"* thành *"CCCD gồm đúng 12 chữ số (VD: 079200123456)"*.
   - *(Gợi ý UX hay)*: Khi người dùng nhập đủ 12 số hợp lệ, có thể hiện 1 dòng hint nhỏ màu xanh bên dưới kiểu: `✓ Hợp lệ — TP. Hồ Chí Minh • Nam • Năm sinh 2000` để người dùng thấy hệ thống nhận diện rất chuyên nghiệp!

2. **Trang Hồ sơ cá nhân (`FE/src/pages/Profile.jsx`):**
   - Trong `handleSaveProfile` (đoạn kiểm tra `!isEmployee && !profile?.identityNumberLocked && form.identityNumber`): thay `cccdRegex` cũ (`^\d{9,12}$`) bằng `validateVietnamCccd(form.identityNumber, { isVi })`.
   - Nếu `!check.valid` → báo lỗi trực tiếp ngay trên form trước khi gọi `PUT /api/v1/profile`.
   - Đặt `maxLength={12}` và chỉ cho nhập số ở ô CCCD khi `!profile.identityNumberLocked`.

3. **Các chuỗi text/i18n (`FE/src/context/LanguageContext.jsx` nếu có):**
   - Đổi mọi nhãn ghi `"CCCD 9-12 chữ số"` / `"9-12 digits"` sang `"CCCD 12 chữ số"` / `"12-digit Citizen ID"`.

---

## 4. Bộ test case gợi ý để QA / FE kiểm thử

| Input CCCD | Kết quả mong đợi | Lý do |
|---|---|---|
| `079200123456` | ✅ Hợp lệ | TP.HCM (`079`), Nam TK 21 (`2`), sinh `2000`, 6 số cuối khác `000000` |
| `001195000001` | ✅ Hợp lệ | Hà Nội (`001`), Nữ TK 20 (`1`), sinh `1995`, 6 số cuối = `000001` |
| `048304987654` | ✅ Hợp lệ | Đà Nẵng (`048`), Nữ TK 21 (`3`), sinh `2004` |
| `079123456` | ❌ Lỗi 422 | Chỉ có 9 chữ số (CMND cũ, không đủ 12 số) |
| `000200123456` | ❌ Lỗi 422 | Mã tỉnh `000` không tồn tại |
| `003200123456` | ❌ Lỗi 422 | Mã tỉnh `003` nằm trong khoảng trống không cấp cho tỉnh nào |
| `079299123456` | ❌ Lỗi 422 | Năm sinh suy ra `2099` > năm hiện tại |
| `079400123456` | ❌ Lỗi 422 | Thế kỷ 22 (`Y=4`, năm `2100`) > năm hiện tại |
| `079200000000` | ❌ Lỗi 422 | 6 số cuối là `000000` |
