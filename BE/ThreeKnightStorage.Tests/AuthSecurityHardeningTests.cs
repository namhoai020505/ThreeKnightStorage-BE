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

    private static string EncryptWithPublicKeyV2(AuthPublicKeyResponse pub, string password, long? timestampMs = null)
    {
        using var serverPub = ECDiffieHellman.Create();
        serverPub.ImportSubjectPublicKeyInfo(
            Convert.FromBase64String(
                pub.PublicKeyPem
                    .Replace("-----BEGIN PUBLIC KEY-----", string.Empty)
                    .Replace("-----END PUBLIC KEY-----", string.Empty)
                    .Replace("\r", string.Empty)
                    .Replace("\n", string.Empty)
                    .Trim()),
            out _);

        using var ephemeral = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var sharedSecret = ephemeral.DeriveRawSecretAgreement(serverPub.PublicKey);
        var iv = RandomNumberGenerator.GetBytes(12);
        var aesKey = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            sharedSecret,
            32,
            salt: iv,
            info: Encoding.UTF8.GetBytes(SecurityConstants.AuthHkdfInfoV2));

        var json = JsonSerializer.Serialize(new
        {
            p = password,
            ts = timestampMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        });
        var plainBytes = Encoding.UTF8.GetBytes(json);
        var cipher = new byte[plainBytes.Length];
        var tag = new byte[16];

        using var aesGcm = new AesGcm(aesKey, 16);
        aesGcm.Encrypt(iv, plainBytes, cipher, tag);

        var cipherAndTag = new byte[cipher.Length + tag.Length];
        Buffer.BlockCopy(cipher, 0, cipherAndTag, 0, cipher.Length);
        Buffer.BlockCopy(tag, 0, cipherAndTag, cipher.Length, tag.Length);

        var ephSpki = ephemeral.ExportSubjectPublicKeyInfo();
        return $"{SecurityConstants.EncryptedPasswordV2Prefix}{pub.KeyId}:{Convert.ToBase64String(ephSpki)}:{Convert.ToBase64String(iv)}:{Convert.ToBase64String(cipherAndTag)}";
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

        var parts = token.Split('.');
        Assert.Equal(5, parts.Length);

        var headerJson = Encoding.UTF8.GetString(Base64UrlEncoder.DecodeBytes(parts[0]));
        Assert.Contains("A256KW", headerJson);
        Assert.Contains("A256CBC-HS512", headerJson);
        Assert.DoesNotContain("Admin", headerJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret.admin@example.com", token, StringComparison.OrdinalIgnoreCase);

        var handler = new JwtSecurityTokenHandler();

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
    public void AuthPayloadCryptoService_DeterministicAcrossRestarts_AndProducesDistinctCiphertexts()
    {
        var jwtOpts = Options.Create(new JwtSettings { Secret = TestJwtSecret });
        var secOpts = Options.Create(new SecuritySettings());

        // Simulate two separate Render instances / restarts with the same JwtSettings:Secret
        using var instanceBeforeRestart = new AuthPayloadCryptoService(secOpts, null, jwtOpts);
        using var instanceAfterRestart = new AuthPayloadCryptoService(secOpts, null, jwtOpts);

        var pub1 = instanceBeforeRestart.GetPublicKey();
        var pub2 = instanceAfterRestart.GetPublicKey();

        Assert.True(pub1.Enabled);
        Assert.Equal(SecurityConstants.AuthPublicKeyV2Algorithm, pub1.Algorithm);
        Assert.Equal(12, pub1.KeyId.Length);
        Assert.Equal(pub1.KeyId, pub2.KeyId);
        Assert.Equal(pub1.PublicKeyPem, pub2.PublicKeyPem);

        // Encrypt using public key fetched BEFORE restart -> decrypt AFTER restart with ZERO 409!
        var enc1 = EncryptWithPublicKeyV2(pub1, "MyStrongP@ss1");
        var enc2 = EncryptWithPublicKeyV2(pub1, "MyStrongP@ss1");

        Assert.NotEqual(enc1, enc2);
        Assert.DoesNotContain("MyStrongP@ss1", enc1);
        Assert.Equal("MyStrongP@ss1", instanceAfterRestart.DecryptPassword(enc1));
        Assert.Equal("MyStrongP@ss1", instanceAfterRestart.DecryptPassword(enc2));

        // Plaintext fallback remains backward compatible
        Assert.Equal("PlainPass123", instanceAfterRestart.DecryptPassword("PlainPass123"));
    }

    [Fact]
    public void AuthPayloadCryptoService_StaleKeyIdOrExpiredTimestamp_ThrowsTypedErrors()
    {
        var jwtOpts = Options.Create(new JwtSettings { Secret = TestJwtSecret });
        using var crypto = new AuthPayloadCryptoService(
            Options.Create(new SecuritySettings { AuthPayloadMaxAgeSeconds = 60 }),
            null,
            jwtOpts);
        var pub = crypto.GetPublicKey();

        // Stale v2 keyId -> Auth.EncryptionKeyExpired (409)
        var staleKeyEx = Assert.Throws<AppConflictException>(() =>
            crypto.DecryptPassword($"{SecurityConstants.EncryptedPasswordV2Prefix}000000000000:AA:BB:CC"));
        Assert.Equal(AuthErrors.EncryptionKeyExpired.Code, staleKeyEx.Error.Code);

        // Legacy v1 payload without configured RSA PEM -> Auth.EncryptionKeyExpired (409 -> FE auto-refreshes to v2)
        var legacyV1Ex = Assert.Throws<AppConflictException>(() =>
            crypto.DecryptPassword($"{SecurityConstants.EncryptedPasswordPrefix}abcdef123456:AAAA"));
        Assert.Equal(AuthErrors.EncryptionKeyExpired.Code, legacyV1Ex.Error.Code);

        // Expired timestamp (10 minutes ago) -> Auth.InvalidEncryptedPayload (422)
        var oldTs = DateTimeOffset.UtcNow.AddMinutes(-10).ToUnixTimeMilliseconds();
        var expiredPayload = EncryptWithPublicKeyV2(pub, "Secret@123", oldTs);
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
            IdentityNumber = "079200123456",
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

        using var crypto = new AuthPayloadCryptoService(Options.Create(securitySettings), null, Options.Create(jwtSettings));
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

        var encryptedPwd = EncryptWithPublicKeyV2(crypto.GetPublicKey(), "StrongPass@2026");
        var loginResp = await authService.LoginAsync(new LoginRequest
        {
            Email = "customer@gmail.com",
            Password = encryptedPwd
        });

        Assert.Equal(5, loginResp.AccessToken.Split('.').Length);
        Assert.Equal("********3456", loginResp.User.IdentityNumber);

        var profile = await authService.GetProfileAsync(13);
        Assert.Equal("079200123456", profile.IdentityNumber);

        var pub = crypto.GetPublicKey();
        await authService.ChangePasswordAsync(13, new ChangePasswordRequest
        {
            CurrentPassword = EncryptWithPublicKeyV2(pub, "StrongPass@2026"),
            NewPassword = EncryptWithPublicKeyV2(pub, "NewPass@2026"),
            ConfirmNewPassword = EncryptWithPublicKeyV2(pub, "NewPass@2026")
        });

        var updatedUser = await db.Users.SingleAsync(u => u.Id == 13);
        Assert.True(BCrypt.Net.BCrypt.Verify("NewPass@2026", updatedUser.PasswordHash));
    }

    [Fact]
    public void ResetPasswordValidator_AllowsIndependentlyEncryptedNewAndConfirmPasswords()
    {
        using var crypto = new AuthPayloadCryptoService(
            Options.Create(new SecuritySettings()),
            null,
            Options.Create(new JwtSettings { Secret = TestJwtSecret }));
        var pub = crypto.GetPublicKey();

        var validator = new ResetPasswordRequestValidator(new OtpSettings());
        var req = new ResetPasswordRequest
        {
            Email = "customer@gmail.com",
            OtpCode = "123456",
            NewPassword = EncryptWithPublicKeyV2(pub, "ResetPass@2026"),
            ConfirmNewPassword = EncryptWithPublicKeyV2(pub, "ResetPass@2026")
        };

        Assert.NotEqual(req.NewPassword, req.ConfirmNewPassword);
        Assert.True(validator.Validate(req).IsValid);
    }
}
