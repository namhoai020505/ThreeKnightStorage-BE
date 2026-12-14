using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Moq;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Application.Validators;
using ThreeKnightStorage.Contracts.Auth;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Persistence;
using ThreeKnightStorage.Infrastructure.Services;
using Xunit;

namespace ThreeKnightStorage.Tests;

public class AuthSecurityHardeningTests
{
    private const string TestJwtSecret = "ThreeKnightStorage.UnitTest.JwtSecretKey.AtLeast32Chars.2026!";

    private static ThreeKnightStorageDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<ThreeKnightStorageDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(x => x.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private static string EncryptWithPublicKey(AuthPublicKeyResponse pub, string password, long? timestampMs = null)
    {
        using var rsa = RSA.Create();
        rsa.ImportFromPem(pub.PublicKeyPem);
        var json = JsonSerializer.Serialize(new
        {
            p = password,
            ts = timestampMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        });
        var cipher = rsa.Encrypt(Encoding.UTF8.GetBytes(json), RSAEncryptionPadding.OaepSHA256);
        return $"{SecurityConstants.EncryptedPasswordPrefix}{pub.KeyId}:{Convert.ToBase64String(cipher)}";
    }

    [Fact]
    public void JwtTokenService_WhenEncryptTokenEnabled_Issues5PartJwe_HidingRolesAndEmail_AndValidatesWithDecryptionKey()
    {
        var jwtSettings = new JwtSettings
        {
            Issuer = "ThreeKnightStorage",
            Audience = "ThreeKnightStorage.Api",
            Secret = TestJwtSecret,
            EncryptToken = true,
            AccessTokenMinutes = 60
        };

        var svc = new JwtTokenService(Options.Create(jwtSettings));
        var user = new User
        {
            Id = 42,
            Email = "secret.admin@example.com",
            Status = UserStatusConstants.Active
        };

        var token = svc.GenerateToken(user, [RoleConstants.Admin, RoleConstants.Customer], "Admin User");

        // Compact JWE always has 5 Base64Url segments (header.encryptedKey.iv.ciphertext.tag)
        var parts = token.Split('.');
        Assert.Equal(5, parts.Length);

        // Decoded header must NOT contain sensitive claims; raw token must NOT expose role or email
        var headerJson = Encoding.UTF8.GetString(Base64UrlEncoder.DecodeBytes(parts[0]));
        Assert.Contains("A256KW", headerJson);
        Assert.Contains("A256CBC-HS512", headerJson);
        Assert.DoesNotContain("Admin", headerJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret.admin@example.com", token, StringComparison.OrdinalIgnoreCase);

        var handler = new JwtSecurityTokenHandler();

        // Validation without TokenDecryptionKey must fail
        var paramsWithoutDecryption = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(TestJwtSecret)),
            ValidateIssuer = true,
            ValidIssuer = jwtSettings.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtSettings.Audience,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero
        };
        Assert.ThrowsAny<SecurityTokenException>(() =>
            handler.ValidateToken(token, paramsWithoutDecryption, out _));

        // Validation WITH TokenDecryptionKey succeeds and recovers exact identity & roles
        var paramsWithDecryption = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(TestJwtSecret)),
            TokenDecryptionKey = new SymmetricSecurityKey(JwtTokenService.ResolveEncryptionKeyBytes(jwtSettings)),
            ValidateIssuer = true,
            ValidIssuer = jwtSettings.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtSettings.Audience,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero
        };

        var principal = handler.ValidateToken(token, paramsWithDecryption, out _);
        Assert.Equal("42", principal.FindFirstValue(ClaimTypes.NameIdentifier));
        Assert.Equal("secret.admin@example.com", principal.FindFirstValue(ClaimTypes.Email));
        Assert.True(principal.IsInRole("Admin"));
        Assert.True(principal.IsInRole("Customer"));
    }

    [Fact]
    public void AuthPayloadCryptoService_EncryptsWithPublicKey_DecryptsCleanly_AndProducesDistinctCiphertexts()
    {
        using var crypto = new AuthPayloadCryptoService(Options.Create(new SecuritySettings()));
        var pub = crypto.GetPublicKey();

        Assert.True(pub.Enabled);
        Assert.Equal(SecurityConstants.AuthPublicKeyAlgorithm, pub.Algorithm);
        Assert.Equal(12, pub.KeyId.Length);
        Assert.Contains("BEGIN PUBLIC KEY", pub.PublicKeyPem);

        var enc1 = EncryptWithPublicKey(pub, "MyStrongP@ss1");
        var enc2 = EncryptWithPublicKey(pub, "MyStrongP@ss1");

        Assert.NotEqual(enc1, enc2); // Random OAEP padding guarantees unique ciphertexts
        Assert.DoesNotContain("MyStrongP@ss1", enc1);
        Assert.Equal("MyStrongP@ss1", crypto.DecryptPassword(enc1));
        Assert.Equal("MyStrongP@ss1", crypto.DecryptPassword(enc2));

        // Plaintext fallback remains backward compatible
        Assert.Equal("PlainPass123", crypto.DecryptPassword("PlainPass123"));
    }

    [Fact]
    public void AuthPayloadCryptoService_StaleKeyIdOrExpiredTimestamp_ThrowsTypedErrors()
    {
        using var crypto = new AuthPayloadCryptoService(Options.Create(new SecuritySettings
        {
            AuthPayloadMaxAgeSeconds = 60
        }));
        var pub = crypto.GetPublicKey();

        // Stale keyId (e.g. after server restart) -> Auth.EncryptionKeyExpired (409)
        var staleKeyEx = Assert.Throws<AppConflictException>(() =>
            crypto.DecryptPassword($"{SecurityConstants.EncryptedPasswordPrefix}000000000000:AAAA"));
        Assert.Equal(AuthErrors.EncryptionKeyExpired.Code, staleKeyEx.Error.Code);

        // Expired timestamp (10 minutes ago) -> Auth.InvalidEncryptedPayload (422)
        var oldTs = DateTimeOffset.UtcNow.AddMinutes(-10).ToUnixTimeMilliseconds();
        var expiredPayload = EncryptWithPublicKey(pub, "Secret@123", oldTs);
        var expiredEx = Assert.Throws<AppValidationException>(() =>
            crypto.DecryptPassword(expiredPayload));
        Assert.Equal(AuthErrors.InvalidEncryptedPayload.Code, expiredEx.Error.Code);
    }

    [Fact]
    public async Task AuthService_LoginWithEncryptedPassword_IssuesJwe_MasksIdentityNumber_AndKeepsFullProfile()
    {
        await using var db = CreateDb();
        var now = DateTimeOffset.UtcNow;
        var customerRole = new Role { Id = 1, Code = RoleConstants.Customer, DisplayName = "Customer" };
        db.Roles.Add(customerRole);

        var user = new User
        {
            Id = 13,
            Email = "customer@gmail.com",
            PhoneNumber = "0901234567",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("StrongPass@2026"),
            Status = UserStatusConstants.Active,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.Users.Add(user);
        db.UserRoles.Add(new UserRole { UserId = 13, RoleId = 1, GrantedAt = now });
        db.CustomerProfiles.Add(new CustomerProfile
        {
            UserId = 13,
            FullName = "Võ Thái Hoàng Khôi",
            IdentityNumber = "079123456789",
            Address = "TP. Hồ Chí Minh",
            CreatedAt = now,
            UpdatedAt = now
        });
        await db.SaveChangesAsync();

        var jwtSettings = new JwtSettings
        {
            Issuer = "ThreeKnightStorage",
            Audience = "ThreeKnightStorage.Api",
            Secret = TestJwtSecret,
            EncryptToken = true,
            AccessTokenMinutes = 60
        };
        var securitySettings = new SecuritySettings
        {
            EnableAuthPayloadEncryption = true,
            MaskIdentityNumberInAuthResponse = true
        };

        using var crypto = new AuthPayloadCryptoService(Options.Create(securitySettings));
        var jwtService = new JwtTokenService(Options.Create(jwtSettings));
        var authService = new AuthService(
            db,
            jwtService,
            Mock.Of<IEmailService>(),
            Mock.Of<IOtpService>(),
            Mock.Of<IGoogleAuthService>(),
            Options.Create(new OtpSettings()),
            Options.Create(jwtSettings),
            NullLogger<AuthService>.Instance,
            crypto,
            Options.Create(securitySettings));

        var encryptedPwd = EncryptWithPublicKey(crypto.GetPublicKey(), "StrongPass@2026");
        var loginResp = await authService.LoginAsync(new LoginRequest
        {
            Email = "customer@gmail.com",
            Password = encryptedPwd
        });

        // 1. AccessToken is an encrypted 5-part JWE
        Assert.Equal(5, loginResp.AccessToken.Split('.').Length);

        // 2. IdentityNumber is masked in login response
        Assert.Equal("********6789", loginResp.User.IdentityNumber);

        // 3. Dedicated Profile endpoint still returns the real CCCD for the authenticated owner
        var profile = await authService.GetProfileAsync(13);
        Assert.Equal("079123456789", profile.IdentityNumber);

        // 4. ChangePassword also accepts independently encrypted fields
        var pub = crypto.GetPublicKey();
        await authService.ChangePasswordAsync(13, new ChangePasswordRequest
        {
            CurrentPassword = EncryptWithPublicKey(pub, "StrongPass@2026"),
            NewPassword = EncryptWithPublicKey(pub, "NewPass@2026"),
            ConfirmNewPassword = EncryptWithPublicKey(pub, "NewPass@2026")
        });

        var updatedUser = await db.Users.SingleAsync(u => u.Id == 13);
        Assert.True(BCrypt.Net.BCrypt.Verify("NewPass@2026", updatedUser.PasswordHash));
    }

    [Fact]
    public void ResetPasswordValidator_AllowsIndependentlyEncryptedNewAndConfirmPasswords()
    {
        using var crypto = new AuthPayloadCryptoService(Options.Create(new SecuritySettings()));
        var pub = crypto.GetPublicKey();

        var validator = new ResetPasswordRequestValidator(new OtpSettings());
        var req = new ResetPasswordRequest
        {
            Email = "customer@gmail.com",
            OtpCode = "123456",
            NewPassword = EncryptWithPublicKey(pub, "ResetPass@2026"),
            ConfirmNewPassword = EncryptWithPublicKey(pub, "ResetPass@2026")
        };

        Assert.NotEqual(req.NewPassword, req.ConfirmNewPassword);
        Assert.True(validator.Validate(req).IsValid);
    }
}
