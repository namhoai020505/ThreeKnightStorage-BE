using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Domain.Common;

public sealed record CccdValidationResult(
    bool IsValid,
    string? ErrorMessage = null,
    string? ProvinceCode = null,
    string? ProvinceName = null,
    string? Gender = null,
    int? BirthYear = null,
    int? Century = null);

/// <summary>
/// Structural validator for 12-digit Vietnamese Citizen Identity Card (CCCD) numbers:
/// [XXX][Y][ZZ][NNNNNN] per Decree 137/2015/ND-CP and Circular 07/2016/TT-BCA.
/// </summary>
public static class VietnamCccdValidator
{
    public static bool TryValidate(
        string? rawCccd,
        out CccdValidationResult result,
        DateOnly? expectedDateOfBirth = null,
        string? expectedGender = null,
        int? currentYear = null)
    {
        if (string.IsNullOrWhiteSpace(rawCccd))
        {
            result = new CccdValidationResult(false, "Vui lòng nhập số CCCD (gồm đúng 12 chữ số).");
            return false;
        }

        var cccd = rawCccd.Trim();

        // 1. Exact 12 numeric digits
        if (cccd.Length != VietnamCccdConstants.ExactLength || !AllAsciiDigits(cccd))
        {
            result = new CccdValidationResult(false, "Số CCCD phải gồm đúng 12 chữ số (0–9).");
            return false;
        }

        // 2. First 3 digits (XXX): valid 63 Vietnam province/municipality code
        var provinceCode = cccd[..VietnamCccdConstants.ProvinceCodeLength];
        if (!VietnamCccdConstants.ProvinceCodes.TryGetValue(provinceCode, out var provinceName))
        {
            result = new CccdValidationResult(
                false,
                $"Mã tỉnh/thành phố '{provinceCode}' (3 số đầu) trong số CCCD không thuộc danh mục 63 tỉnh/thành Việt Nam hợp lệ.");
            return false;
        }

        // 3. Digit 4 (Y): century + gender (even = male, odd = female) & Digits 5-6 (ZZ): 2-digit birth year
        var yDigit = cccd[VietnamCccdConstants.CenturyGenderIndex] - '0';
        var zz = int.Parse(cccd.AsSpan(VietnamCccdConstants.BirthYearStartIndex, VietnamCccdConstants.BirthYearLength));
        var centuryOffset = yDigit / 2;
        var century = VietnamCccdConstants.BaseCentury + centuryOffset;
        var birthYear = VietnamCccdConstants.MinBirthYear + (centuryOffset * 100) + zz;
        var gender = (yDigit % 2 == 0) ? VietnamCccdConstants.GenderMale : VietnamCccdConstants.GenderFemale;

        var effectiveCurrentYear = currentYear ?? DateTime.UtcNow.AddHours(TimezoneConstants.VietnamUtcOffsetHours).Year;
        if (birthYear < VietnamCccdConstants.MinBirthYear || birthYear > effectiveCurrentYear)
        {
            result = new CccdValidationResult(
                false,
                $"Mã thế kỷ/giới tính và năm sinh (vị trí 4–6, suy ra năm {birthYear}) trong số CCCD không hợp lệ.");
            return false;
        }

        // Optional cross-check if caller provides Gender or DateOfBirth
        if (!string.IsNullOrWhiteSpace(expectedGender))
        {
            var normalizedExpectedGender = expectedGender.Trim().ToLowerInvariant();
            var expectsMale = normalizedExpectedGender is "male" or "nam" or "m";
            var expectsFemale = normalizedExpectedGender is "female" or "nu" or "nữ" or "f";
            if ((expectsMale && gender != VietnamCccdConstants.GenderMale) ||
                (expectsFemale && gender != VietnamCccdConstants.GenderFemale))
            {
                result = new CccdValidationResult(
                    false,
                    "Chữ số thứ 4 của CCCD không khớp với giới tính đã chọn (Nam là số chẵn, Nữ là số lẻ).");
                return false;
            }
        }

        if (expectedDateOfBirth.HasValue && expectedDateOfBirth.Value.Year != birthYear)
        {
            result = new CccdValidationResult(
                false,
                $"Năm sinh suy ra từ CCCD ({birthYear}) không khớp với ngày sinh đã nhập ({expectedDateOfBirth.Value.Year}).");
            return false;
        }

        // 4. Last 6 digits (NNNNNN): must not be 000000 (000001..999999 allowed)
        var randomSuffix = cccd[VietnamCccdConstants.RandomSuffixStartIndex..];
        if (string.Equals(randomSuffix, VietnamCccdConstants.InvalidAllZeroSuffix, StringComparison.Ordinal))
        {
            result = new CccdValidationResult(false, "6 chữ số cuối của CCCD không được là 000000.");
            return false;
        }

        result = new CccdValidationResult(
            IsValid: true,
            ErrorMessage: null,
            ProvinceCode: provinceCode,
            ProvinceName: provinceName,
            Gender: gender,
            BirthYear: birthYear,
            Century: century);
        return true;
    }

    private static bool AllAsciiDigits(string value)
    {
        foreach (var ch in value)
        {
            if (ch is < '0' or > '9')
                return false;
        }
        return true;
    }
}
