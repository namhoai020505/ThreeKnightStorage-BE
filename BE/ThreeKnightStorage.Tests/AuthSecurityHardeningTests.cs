using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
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

    [Fact]
    public void JwtTokenService_RefreshToken_IsEncryptedJwe_AndCannotBeUsedAsAccessToken()
    {
        var jwtSettings = new JwtSettings
        {
            Issuer = "ThreeKnightStorage",
            Audience = "ThreeKnightStorage.Api",
            Secret = TestJwtSecret,
            EncryptToken = true,
            AccessTokenMinutes = 60,
            RefreshTokenDays = 7,
            RememberMeRefreshTokenDays = 30
        };

        var svc = new JwtTokenService(Options.Create(jwtSettings));
        var user = new User
        {
            Id = 99,
            Email = "persistent.user@example.com",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("StrongPass@2026"),
            Status = UserStatusConstants.Active
        };

        var accessToken = svc.GenerateToken(user, [RoleConstants.Customer], "Persistent User");
        var refreshRemember = svc.GenerateRefreshToken(user, rememberMe: true, out var rememberDays);
        var refreshSession = svc.GenerateRefreshToken(user, rememberMe: false, out var sessionDays);

        Assert.Equal(30, rememberDays);
        Assert.Equal(7, sessionDays);
        Assert.Equal(5, refreshRemember.Split('.').Length);
        Assert.DoesNotContain("persistent.user@example.com", refreshRemember, StringComparison.OrdinalIgnoreCase);

        // Validating refresh token succeeds and extracts exact metadata
        var payloadRemember = svc.ValidateRefreshToken(refreshRemember);
        Assert.NotNull(payloadRemember);
        Assert.Equal(99, payloadRemember.UserId);
        Assert.True(payloadRemember.RememberMe);
        Assert.Equal(svc.ComputeSecurityStamp(user.PasswordHash), payloadRemember.SecurityStamp);
        Assert.InRange((payloadRemember.ExpiresAt - DateTimeOffset.UtcNow).TotalDays, 29.5, 30.1);

        var payloadSession = svc.ValidateRefreshToken(refreshSession);
        Assert.NotNull(payloadSession);
        Assert.False(payloadSession.RememberMe);
        Assert.InRange((payloadSession.ExpiresAt - DateTimeOffset.UtcNow).TotalDays, 6.5, 7.1);

        // Access token MUST NOT be accepted as a refresh token
        Assert.Null(svc.ValidateRefreshToken(accessToken));

        // Refresh token MUST NOT be accepted as an API access token (distinct audience + token_use)
        var handler = new JwtSecurityTokenHandler();
        var apiAccessValidation = new TokenValidationParameters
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
        Assert.ThrowsAny<SecurityTokenException>(() =>
            handler.ValidateToken(refreshRemember, apiAccessValidation, out _));
    }

    [Fact]
    public async Task AuthService_RefreshTokenFlow_RespectsRememberMe_RotatesTokens_AndRevokesOnLogout()
    {
        await using var db = CreateDb();
        var now = DateTimeOffset.UtcNow;
        db.Roles.Add(new Role { Id = 1, Code = RoleConstants.Customer, DisplayName = "Customer" });
        db.Users.Add(new User
        {
            Id = 21,
            Email = "staylogged@gmail.com",
            PhoneNumber = "0912345678",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("KeepMe@2026"),
            Status = UserStatusConstants.Active,
            CreatedAt = now,
            UpdatedAt = now
        });
        db.UserRoles.Add(new UserRole { UserId = 21, RoleId = 1, GrantedAt = now });
        db.CustomerProfiles.Add(new CustomerProfile
        {
            UserId = 21,
            FullName = "Nguyễn Văn Bền",
            IdentityNumber = "079200654321",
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
            AccessTokenMinutes = 60,
            RefreshTokenDays = 7,
            RememberMeRefreshTokenDays = 30
        };
        var securitySettings = new SecuritySettings { MaskIdentityNumberInAuthResponse = true };

        using var memoryCache = new MemoryCache(new MemoryCacheOptions());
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
            Options.Create(securitySettings),
            memoryCache);

        // 1. Login with RememberMe = true -> 30-day refresh token
        var loginRemember = await authService.LoginAsync(new LoginRequest
        {
            Email = "staylogged@gmail.com",
            Password = "KeepMe@2026",
            RememberMe = true
        });
        Assert.True(loginRemember.RememberMe);
        Assert.Equal(30, loginRemember.RefreshTokenExpiresInDays);
        Assert.Equal(5, loginRemember.RefreshToken.Split('.').Length);

        // 2. Refresh issues new access & rotated refresh token preserving RememberMe = true
        var refreshed = await authService.RefreshTokenAsync(new RefreshTokenRequest
        {
            RefreshToken = loginRemember.RefreshToken
        });
        Assert.True(refreshed.RememberMe);
        Assert.Equal(30, refreshed.RefreshTokenExpiresInDays);
        Assert.NotEqual(loginRemember.AccessToken, refreshed.AccessToken);
        Assert.NotEqual(loginRemember.RefreshToken, refreshed.RefreshToken);
        Assert.Equal("********4321", refreshed.User.IdentityNumber);

        // 3. Passing access token or malformed string to /refresh is rejected with 401
        var accessAsRefreshEx = await Assert.ThrowsAsync<AppUnauthorizedException>(() =>
            authService.RefreshTokenAsync(new RefreshTokenRequest { RefreshToken = refreshed.AccessToken }));
        Assert.Equal(AuthErrors.RefreshTokenInvalid.Code, accessAsRefreshEx.Error.Code);

        var garbageEx = await Assert.ThrowsAsync<AppUnauthorizedException>(() =>
            authService.RefreshTokenAsync(new RefreshTokenRequest { RefreshToken = "not-a-valid-token" }));
        Assert.Equal(AuthErrors.RefreshTokenInvalid.Code, garbageEx.Error.Code);

        // 4. Logout revokes the refresh token immediately
        await authService.LogoutAsync(new LogoutRequest { RefreshToken = refreshed.RefreshToken });
        var revokedEx = await Assert.ThrowsAsync<AppUnauthorizedException>(() =>
            authService.RefreshTokenAsync(new RefreshTokenRequest { RefreshToken = refreshed.RefreshToken }));
        Assert.Equal(AuthErrors.RefreshTokenInvalid.Code, revokedEx.Error.Code);

        // Empty logout succeeds silently
        await authService.LogoutAsync(new LogoutRequest { RefreshToken = null });

        // 5. Login with RememberMe = false -> 7-day refresh token
        var loginSession = await authService.LoginAsync(new LoginRequest
        {
            Email = "staylogged@gmail.com",
            Password = "KeepMe@2026",
            RememberMe = false
        });
        Assert.False(loginSession.RememberMe);
        Assert.Equal(7, loginSession.RefreshTokenExpiresInDays);
    }

    [Fact]
    public async Task AuthService_PasswordChangeOrAccountLock_ImmediatelyInvalidatesRefreshTokens()
    {
        await using var db = CreateDb();
        var now = DateTimeOffset.UtcNow;
        db.Roles.Add(new Role { Id = 1, Code = RoleConstants.Customer, DisplayName = "Customer" });
        var user = new User
        {
            Id = 22,
            Email = "secstamp@gmail.com",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("Initial@2026"),
            Status = UserStatusConstants.Active,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.Users.Add(user);
        db.UserRoles.Add(new UserRole { UserId = 22, RoleId = 1, GrantedAt = now });
        await db.SaveChangesAsync();

        var jwtSettings = new JwtSettings
        {
            Issuer = "ThreeKnightStorage",
            Audience = "ThreeKnightStorage.Api",
            Secret = TestJwtSecret,
            EncryptToken = true,
            AccessTokenMinutes = 60,
            RefreshTokenDays = 7,
            RememberMeRefreshTokenDays = 30
        };
        using var memoryCache = new MemoryCache(new MemoryCacheOptions());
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
            null,
            Options.Create(new SecuritySettings()),
            memoryCache);

        var initialLogin = await authService.LoginAsync(new LoginRequest
        {
            Email = "secstamp@gmail.com",
            Password = "Initial@2026",
            RememberMe = true
        });

        // Password change invalidates old refresh token via security stamp mismatch
        await authService.ChangePasswordAsync(22, new ChangePasswordRequest
        {
            CurrentPassword = "Initial@2026",
            NewPassword = "Rotated@2026",
            ConfirmNewPassword = "Rotated@2026"
        });

        var afterPwdChangeEx = await Assert.ThrowsAsync<AppUnauthorizedException>(() =>
            authService.RefreshTokenAsync(new RefreshTokenRequest { RefreshToken = initialLogin.RefreshToken }));
        Assert.Equal(AuthErrors.RefreshTokenInvalid.Code, afterPwdChangeEx.Error.Code);

        // Re-login with new password works
        var freshLogin = await authService.LoginAsync(new LoginRequest
        {
            Email = "secstamp@gmail.com",
            Password = "Rotated@2026",
            RememberMe = true
        });

        // Locking account rejects refresh (403 Auth.AccountLocked)
        user.Status = UserStatusConstants.Locked;
        await db.SaveChangesAsync();
        var lockedEx = await Assert.ThrowsAsync<AppForbiddenException>(() =>
            authService.RefreshTokenAsync(new RefreshTokenRequest { RefreshToken = freshLogin.RefreshToken }));
        Assert.Equal(AuthErrors.AccountLocked.Code, lockedEx.Error.Code);

        // Disabling account rejects refresh (401 Auth.RefreshTokenInvalid)
        user.Status = UserStatusConstants.Disabled;
        await db.SaveChangesAsync();
        var disabledEx = await Assert.ThrowsAsync<AppUnauthorizedException>(() =>
            authService.RefreshTokenAsync(new RefreshTokenRequest { RefreshToken = freshLogin.RefreshToken }));
        Assert.Equal(AuthErrors.RefreshTokenInvalid.Code, disabledEx.Error.Code);
    }
}
