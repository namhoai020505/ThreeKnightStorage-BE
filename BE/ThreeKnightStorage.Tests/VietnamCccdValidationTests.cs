using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Application.Validators;
using ThreeKnightStorage.Contracts.Auth;
using ThreeKnightStorage.Domain.Common;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Persistence;
using ThreeKnightStorage.Infrastructure.Services;
using Xunit;

namespace ThreeKnightStorage.Tests;

public class VietnamCccdValidationTests
{
    private static ThreeKnightStorageDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<ThreeKnightStorageDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(x => x.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    [Fact]
    public void ProvinceCatalog_HasExact63ValidVietnamProvinceCodes()
    {
        Assert.Equal(63, VietnamCccdConstants.ProvinceCodes.Count);
        Assert.Equal("Hà Nội", VietnamCccdConstants.ProvinceCodes["001"]);
        Assert.Equal("Hải Phòng", VietnamCccdConstants.ProvinceCodes["031"]);
        Assert.Equal("Đà Nẵng", VietnamCccdConstants.ProvinceCodes["048"]);
        Assert.Equal("TP. Hồ Chí Minh", VietnamCccdConstants.ProvinceCodes["079"]);
        Assert.Equal("Cà Mau", VietnamCccdConstants.ProvinceCodes["096"]);
        Assert.False(VietnamCccdConstants.ProvinceCodes.ContainsKey("000"));
        Assert.False(VietnamCccdConstants.ProvinceCodes.ContainsKey("003"));
        Assert.False(VietnamCccdConstants.ProvinceCodes.ContainsKey("028"));
        Assert.False(VietnamCccdConstants.ProvinceCodes.ContainsKey("097"));
    }

    [Theory]
    [InlineData("001095000001", "001", "Hà Nội", "male", 1995, 20)]
    [InlineData("031198123456", "031", "Hải Phòng", "female", 1998, 20)]
    [InlineData("048200999999", "048", "Đà Nẵng", "male", 2000, 21)]
    [InlineData("079304654321", "079", "TP. Hồ Chí Minh", "female", 2004, 21)]
    [InlineData("096225000010", "096", "Cà Mau", "male", 2025, 21)]
    public void TryValidate_ValidCccd_ReturnsTrueWithParsedMetadata(
        string cccd,
        string expectedProvinceCode,
        string expectedProvinceName,
        string expectedGender,
        int expectedBirthYear,
        int expectedCentury)
    {
        var ok = VietnamCccdValidator.TryValidate(cccd, out var result, currentYear: 2026);

        Assert.True(ok);
        Assert.True(result.IsValid);
        Assert.Null(result.ErrorMessage);
        Assert.Equal(expectedProvinceCode, result.ProvinceCode);
        Assert.Equal(expectedProvinceName, result.ProvinceName);
        Assert.Equal(expectedGender, result.Gender);
        Assert.Equal(expectedBirthYear, result.BirthYear);
        Assert.Equal(expectedCentury, result.Century);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("079123456")]       // 9 digits (legacy CMND) -> rejected
    [InlineData("07920012345")]     // 11 digits -> rejected
    [InlineData("0792001234567")]   // 13 digits -> rejected
    [InlineData("07920012345a")]    // non-digit -> rejected
    [InlineData("000200123456")]    // invalid province code 000
    [InlineData("003200123456")]    // unassigned gap province code 003
    [InlineData("029200123456")]    // unassigned gap province code 029
    [InlineData("097200123456")]    // out of 001..096 range
    [InlineData("079299123456")]    // birth year 2099 > 2026 (future)
    [InlineData("079400123456")]    // century 22 year 2100 > 2026 (future)
    [InlineData("079200000000")]    // last 6 digits all zeros 000000
    public void TryValidate_InvalidCccd_ReturnsFalseWithClearReason(string invalidCccd)
    {
        var ok = VietnamCccdValidator.TryValidate(invalidCccd, out var result, currentYear: 2026);

        Assert.False(ok);
        Assert.False(result.IsValid);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Fact]
    public void TryValidate_OptionalGenderAndDobCrossCheck_ValidatesConsistency()
    {
        // 079 2 04 123456 -> TP.HCM, male (2 = even), birth year 2004
        Assert.True(VietnamCccdValidator.TryValidate(
            "079204123456",
            out _,
            expectedDateOfBirth: new DateOnly(2004, 5, 10),
            expectedGender: "male",
            currentYear: 2026));

        // Gender mismatch (female expects odd digit)
        Assert.False(VietnamCccdValidator.TryValidate(
            "079204123456",
            out var genderMismatch,
            expectedGender: "female",
            currentYear: 2026));
        Assert.Contains("giới tính", genderMismatch.ErrorMessage!);

        // Birth year mismatch
        Assert.False(VietnamCccdValidator.TryValidate(
            "079204123456",
            out var dobMismatch,
            expectedDateOfBirth: new DateOnly(2003, 5, 10),
            currentYear: 2026));
        Assert.Contains("năm sinh", dobMismatch.ErrorMessage!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RegisterRequestValidator_EnforcesStrict12DigitVietnamCccd()
    {
        var validator = new RegisterRequestValidator();

        var validReq = new RegisterRequest
        {
            FullName = "Nguyễn Văn A",
            Email = "valid.cccd@example.com",
            Password = "Password@123",
            PhoneNumber = "0901234567",
            IdentityNumber = "079200123456"
        };
        Assert.True(validator.Validate(validReq).IsValid);

        var invalidProvinceReq = new RegisterRequest
        {
            FullName = "Nguyễn Văn A",
            Email = "invalid.cccd@example.com",
            Password = "Password@123",
            PhoneNumber = "0901234567",
            IdentityNumber = "003200123456"
        };
        var invalidRes = validator.Validate(invalidProvinceReq);
        Assert.False(invalidRes.IsValid);
        Assert.Contains(invalidRes.Errors, e => e.PropertyName == nameof(RegisterRequest.IdentityNumber));
    }

    [Fact]
    public async Task AuthService_RegisterAndFirstTimeProfileCccd_RejectsInvalidFormat_AndPreservesLockedCccdRule()
    {
        await using var db = CreateDb();
        var now = DateTimeOffset.UtcNow;
        db.Roles.Add(new Role { Id = 1, Code = RoleConstants.Customer, DisplayName = "Customer" });
        db.Users.Add(new User
        {
            Id = 50,
            Email = "google.user@example.com",
            PhoneNumber = "0909888777",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("Temp@123456"),
            Status = UserStatusConstants.Active,
            CreatedAt = now,
            UpdatedAt = now
        });
        db.UserRoles.Add(new UserRole { UserId = 50, RoleId = 1, GrantedAt = now });
        db.CustomerProfiles.Add(new CustomerProfile
        {
            UserId = 50,
            FullName = "Google User",
            IdentityNumber = null, // Google account setting CCCD for first time
            CreatedAt = now,
            UpdatedAt = now
        });
        await db.SaveChangesAsync();

        var authService = new AuthService(
            db,
            Mock.Of<IJwtTokenService>(),
            Mock.Of<IEmailService>(),
            Mock.Of<IOtpService>(),
            Mock.Of<IGoogleAuthService>(),
            Options.Create(new OtpSettings()),
            Options.Create(new JwtSettings { Secret = "ThreeKnightStorage.UnitTest.JwtSecretKey.AtLeast32Chars.2026!" }),
            NullLogger<AuthService>.Instance);

        // 1. RegisterAsync rejects invalid CCCD (all-zero last 6 digits)
        var regEx = await Assert.ThrowsAsync<AppValidationException>(() => authService.RegisterAsync(new RegisterRequest
        {
            FullName = "Test User",
            Email = "new.user@example.com",
            Password = "Password@123",
            PhoneNumber = "0901112223",
            IdentityNumber = "079200000000"
        }));
        Assert.Equal("Auth.InvalidIdentityNumberFormat", regEx.Error.Code);

        // 2. Google user setting CCCD first time with invalid province code -> rejected
        var firstSetEx = await Assert.ThrowsAsync<AppValidationException>(() => authService.UpdateProfileAsync(50, new UpdateCustomerProfileRequest
        {
            FullName = "Google User",
            PhoneNumber = "0909888777",
            IdentityNumber = "000200123456"
        }));
        Assert.Equal("Auth.InvalidIdentityNumberFormat", firstSetEx.Error.Code);

        // 3. Google user setting valid 12-digit CCCD -> succeeds and locks CCCD
        var updatedProfile = await authService.UpdateProfileAsync(50, new UpdateCustomerProfileRequest
        {
            FullName = "Google User",
            PhoneNumber = "0909888777",
            IdentityNumber = "079301654321"
        });
        Assert.Equal("079301654321", updatedProfile.IdentityNumber);
        Assert.True(updatedProfile.IdentityNumberLocked);

        // 4. Subsequent attempt to change locked CCCD -> still throws Profile.IdentityNumberLocked
        var lockedEx = await Assert.ThrowsAsync<AppValidationException>(() => authService.UpdateProfileAsync(50, new UpdateCustomerProfileRequest
        {
            FullName = "Google User",
            PhoneNumber = "0909888777",
            IdentityNumber = "001200654321"
        }));
        Assert.Equal(AuthErrors.IdentityNumberLocked.Code, lockedEx.Error.Code);
    }
}
