using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Application.Validators;
using ThreeKnightStorage.Contracts.Auth;
using ThreeKnightStorage.Contracts.Common;
using ThreeKnightStorage.Controllers;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Persistence;
using ThreeKnightStorage.Infrastructure.Services;
using Xunit;

namespace ThreeKnightStorage.Tests;

public class ForgotPasswordAndOtpTests
{
    private static ThreeKnightStorageDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<ThreeKnightStorageDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(x => x.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private static (AuthService Service, OtpService Otp, Mock<IEmailService> Email, MemoryCache Cache) CreateSut(
        ThreeKnightStorageDbContext db,
        OtpSettings? settings = null)
    {
        var otpSettings = settings ?? new OtpSettings();
        var cache = new MemoryCache(new MemoryCacheOptions());
        var otpService = new OtpService(cache, Options.Create(otpSettings));
        var emailMock = new Mock<IEmailService>();
        var jwtMock = new Mock<IJwtTokenService>();
        jwtMock.Setup(j => j.GenerateToken(It.IsAny<User>(), It.IsAny<IEnumerable<string>>(), It.IsAny<string>()))
               .Returns("jwt-token");

        var auth = new AuthService(
            db,
            jwtMock.Object,
            emailMock.Object,
            otpService,
            Mock.Of<IGoogleAuthService>(),
            Options.Create(otpSettings),
            Options.Create(new JwtSettings()),
            NullLogger<AuthService>.Instance);

        return (auth, otpService, emailMock, cache);
    }

    private static async Task<User> SeedUserAsync(
        ThreeKnightStorageDbContext db,
        long id,
        string email,
        string status,
        string? passwordHash = null,
        string fullName = "Nguyen Van A")
    {
        var role = await db.Roles.FirstOrDefaultAsync(r => r.Code == RoleConstants.Customer);
        if (role == null)
        {
            role = new Role { Id = 1, Code = RoleConstants.Customer, DisplayName = "Customer" };
            db.Roles.Add(role);
        }

        var user = new User
        {
            Id = id,
            Email = email.Trim().ToLowerInvariant(),
            PasswordHash = passwordHash ?? BCrypt.Net.BCrypt.HashPassword("OldPass@123"),
            Status = status,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
            CustomerProfile = new CustomerProfile
            {
                FullName = fullName,
                CreatedAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow
            }
        };
        user.UserRoleUsers.Add(new UserRole
        {
            Role = role,
            RoleId = role.Id,
            GrantedAt = DateTimeOffset.UtcNow
        });

        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    [Fact]
    public async Task ForgotPassword_ActiveUser_SendsPasswordResetEmail_AndReturnsConfiguredLimits()
    {
        await using var db = CreateDb();
        await SeedUserAsync(db, 1, "active@test.com", UserStatusConstants.Active, fullName: "Tran Minh");
        var customSettings = new OtpSettings
        {
            ExpirationMinutes = 12,
            CodeLength = 6,
            ResendCooldownSeconds = 90,
            MaxRequestsPerHour = 4,
            RateLimitWindowMinutes = 45,
            MaxRequestsPerIpPerHour = 15
        };
        var (auth, _, emailMock, _) = CreateSut(db, customSettings);

        string? capturedOtp = null;
        int capturedExpiry = 0;
        emailMock
            .Setup(e => e.SendPasswordResetOtpEmailAsync("active@test.com", "Tran Minh", It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, string, int, CancellationToken>((_, _, code, exp, _) =>
            {
                capturedOtp = code;
                capturedExpiry = exp;
            })
            .Returns(Task.CompletedTask);

        var result = await auth.ForgotPasswordAsync(new ForgotPasswordRequest { Email = "  Active@Test.com " }, default, "192.168.1.10");

        Assert.Equal(90, result.CooldownSeconds);
        Assert.Equal(12, result.ExpirationMinutes);
        Assert.Equal(4, result.MaxRequestsPerHour);
        Assert.Equal(45, result.RateLimitWindowMinutes);
        Assert.NotNull(capturedOtp);
        Assert.Equal(6, capturedOtp!.Length);
        Assert.Equal(12, capturedExpiry);
        emailMock.Verify(e => e.SendOtpEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ForgotPassword_UnknownEmail_DoesNotSendEmail_AndEnforcesIdenticalCooldown()
    {
        await using var db = CreateDb();
        var (auth, _, emailMock, _) = CreateSut(db, new OtpSettings { ResendCooldownSeconds = 75 });

        var first = await auth.ForgotPasswordAsync(new ForgotPasswordRequest { Email = "ghost@test.com" }, default, "10.0.0.1");
        Assert.Equal(75, first.CooldownSeconds);

        var ex = await Assert.ThrowsAsync<AppTooManyRequestsException>(() =>
            auth.ForgotPasswordAsync(new ForgotPasswordRequest { Email = "ghost@test.com" }, default, "10.0.0.1"));
        Assert.Equal("Auth.OtpCooldown", ex.Error.Code);

        emailMock.Verify(e => e.SendPasswordResetOtpEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(UserStatusConstants.Locked)]
    [InlineData(UserStatusConstants.Disabled)]
    public async Task ForgotPassword_NonActiveAccount_DoesNotSendEmail_AndStillThrottles(string status)
    {
        await using var db = CreateDb();
        await SeedUserAsync(db, 1, "blocked@test.com", status);
        var (auth, otp, emailMock, _) = CreateSut(db);

        await auth.ForgotPasswordAsync(new ForgotPasswordRequest { Email = "blocked@test.com" }, default, "10.0.0.2");

        emailMock.Verify(e => e.SendPasswordResetOtpEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.True(otp.IsInCooldown("blocked@test.com", OtpConstants.Purposes.ForgotPassword));
        Assert.False(otp.VerifyOtp("blocked@test.com", "123456", OtpConstants.Purposes.ForgotPassword));
    }

    [Fact]
    public async Task ForgotPassword_ExceedingConfiguredHourlyLimit_ThrowsTooManyRequestsWithDynamicMessage()
    {
        await using var db = CreateDb();
        await SeedUserAsync(db, 1, "limit@test.com", UserStatusConstants.Active);
        var settings = new OtpSettings
        {
            MaxRequestsPerHour = 3,
            RateLimitWindowMinutes = 30,
            ResendCooldownSeconds = 60,
            MaxRequestsPerIpPerHour = 50
        };
        var (auth, _, _, cache) = CreateSut(db, settings);

        for (var i = 0; i < 3; i++)
        {
            await auth.ForgotPasswordAsync(new ForgotPasswordRequest { Email = "limit@test.com" }, default, "10.0.0.3");
            // Simulate cooldown expiration while preserving hourly window counter
            cache.Remove($"{OtpConstants.CacheKeyPrefixes.Cooldown}:limit@test.com");
        }

        var ex = await Assert.ThrowsAsync<AppTooManyRequestsException>(() =>
            auth.ForgotPasswordAsync(new ForgotPasswordRequest { Email = "limit@test.com" }, default, "10.0.0.3"));

        Assert.Equal("Auth.OtpHourlyLimitExceeded", ex.Error.Code);
        Assert.Contains("30 minutes", ex.Error.Description);
        Assert.Contains("3 times", ex.Error.Description);
    }

    [Fact]
    public async Task ForgotPassword_ExceedingIpHourlyLimit_BlocksEmailSpraying()
    {
        await using var db = CreateDb();
        var settings = new OtpSettings
        {
            MaxRequestsPerIpPerHour = 2,
            MaxRequestsPerHour = 5,
            RateLimitWindowMinutes = 60
        };
        var (auth, _, _, _) = CreateSut(db, settings);

        await auth.ForgotPasswordAsync(new ForgotPasswordRequest { Email = "a@test.com" }, default, "203.0.113.5");
        await auth.ForgotPasswordAsync(new ForgotPasswordRequest { Email = "b@test.com" }, default, "203.0.113.5");

        var ex = await Assert.ThrowsAsync<AppTooManyRequestsException>(() =>
            auth.ForgotPasswordAsync(new ForgotPasswordRequest { Email = "c@test.com" }, default, "203.0.113.5"));

        Assert.Equal("Auth.OtpIpHourlyLimitExceeded", ex.Error.Code);
        Assert.Contains("2 times", ex.Error.Description);
    }

    [Fact]
    public async Task ForgotPassword_SmtpFailure_InvalidatesOrphanedOtp_AndKeepsCooldown()
    {
        await using var db = CreateDb();
        await SeedUserAsync(db, 1, "smtp@test.com", UserStatusConstants.Active);
        var (auth, otp, emailMock, _) = CreateSut(db);

        string? issuedCode = null;
        emailMock
            .Setup(e => e.SendPasswordResetOtpEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, string, int, CancellationToken>((_, _, code, _, _) => issuedCode = code)
            .ThrowsAsync(new InvalidOperationException("SMTP down"));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            auth.ForgotPasswordAsync(new ForgotPasswordRequest { Email = "smtp@test.com" }, default, "10.0.0.4"));

        Assert.NotNull(issuedCode);
        Assert.False(otp.VerifyOtp("smtp@test.com", issuedCode!, OtpConstants.Purposes.ForgotPassword));
        Assert.True(otp.IsInCooldown("smtp@test.com", OtpConstants.Purposes.ForgotPassword));
    }

    [Fact]
    public void OtpService_IsolatesCodesAndLockoutByPurpose_WhileSharingInboxQuota()
    {
        var cache = new MemoryCache(new MemoryCacheOptions());
        var otp = new OtpService(cache, Options.Create(new OtpSettings
        {
            MaxRequestsPerHour = 2,
            MaxFailedAttempts = 2,
            ResendCooldownSeconds = 60
        }));

        var registerCode = otp.GenerateAndStoreOtp("user@test.com", OtpConstants.Purposes.Register);

        // Register OTP cannot verify forgot_password flow
        Assert.True(otp.VerifyOtp("user@test.com", registerCode, OtpConstants.Purposes.Register));
        Assert.False(otp.VerifyOtp("user@test.com", registerCode, OtpConstants.Purposes.ForgotPassword));

        // Cooldown is shared across purposes so alternating endpoints cannot spam the inbox
        Assert.True(otp.IsInCooldown("user@test.com", OtpConstants.Purposes.ForgotPassword));

        // Second request under forgot_password shares hourly quota (1 + 1 = 2 == limit)
        var resetCode = otp.GenerateAndStoreOtp("user@test.com", OtpConstants.Purposes.ForgotPassword);
        Assert.True(otp.HasExceededHourlyLimit("user@test.com", OtpConstants.Purposes.Register));
        Assert.True(otp.HasExceededHourlyLimit("user@test.com", OtpConstants.Purposes.ForgotPassword));

        // Forgot_password OTP cannot verify register flow
        Assert.False(otp.VerifyOtp("user@test.com", resetCode, OtpConstants.Purposes.Register));
        Assert.True(otp.VerifyOtp("user@test.com", resetCode, OtpConstants.Purposes.ForgotPassword));

        // Brute-forcing forgot_password locks out forgot_password only, leaving register unaffected
        otp.RecordFailedAttempt("user@test.com", OtpConstants.Purposes.ForgotPassword);
        otp.RecordFailedAttempt("user@test.com", OtpConstants.Purposes.ForgotPassword);
        Assert.True(otp.IsLockedOut("user@test.com", OtpConstants.Purposes.ForgotPassword));
        Assert.False(otp.IsLockedOut("user@test.com", OtpConstants.Purposes.Register));
    }

    [Fact]
    public void OtpService_FixedWindow_DoesNotExtendExpiryOnSubsequentRequests()
    {
        var inner = new MemoryCache(new MemoryCacheOptions());
        var trackingCache = new TrackingMemoryCache(inner);
        var otp = new OtpService(trackingCache, Options.Create(new OtpSettings
        {
            RateLimitWindowMinutes = 60,
            MaxRequestsPerHour = 5
        }));

        otp.GenerateAndStoreOtp("window@test.com", OtpConstants.Purposes.ForgotPassword);
        var firstTtl = trackingCache.LastRelativeExpiry($"{OtpConstants.CacheKeyPrefixes.Hourly}:window@test.com");

        otp.GenerateAndStoreOtp("window@test.com", OtpConstants.Purposes.ForgotPassword);
        var secondTtl = trackingCache.LastRelativeExpiry($"{OtpConstants.CacheKeyPrefixes.Hourly}:window@test.com");

        Assert.NotNull(firstTtl);
        Assert.NotNull(secondTtl);
        Assert.True(secondTtl!.Value <= firstTtl!.Value,
            $"Expected fixed window remaining TTL ({secondTtl}) <= initial window TTL ({firstTtl}).");
    }

    [Fact]
    public async Task ResetPassword_ValidOtp_UpdatesHash_WritesAuditLog_AndPreventsReplay()
    {
        await using var db = CreateDb();
        await SeedUserAsync(db, 10, "reset@test.com", UserStatusConstants.Active);
        var (auth, _, emailMock, _) = CreateSut(db);

        string? sentOtp = null;
        emailMock
            .Setup(e => e.SendPasswordResetOtpEmailAsync("reset@test.com", It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, string, int, CancellationToken>((_, _, code, _, _) => sentOtp = code)
            .Returns(Task.CompletedTask);

        await auth.ForgotPasswordAsync(new ForgotPasswordRequest { Email = "reset@test.com" }, default, "10.0.0.10");

        await auth.ResetPasswordAsync(new ResetPasswordRequest
        {
            Email = "RESET@test.com",
            OtpCode = sentOtp!,
            NewPassword = "NewStrong@456",
            ConfirmNewPassword = "NewStrong@456"
        }, default, "10.0.0.11");

        var updatedUser = await db.Users.SingleAsync(u => u.Id == 10);
        Assert.True(BCrypt.Net.BCrypt.Verify("NewStrong@456", updatedUser.PasswordHash));
        Assert.False(BCrypt.Net.BCrypt.Verify("OldPass@123", updatedUser.PasswordHash));

        var audit = await db.AuditLogs.SingleAsync();
        Assert.Equal(10, audit.ActorUserId);
        Assert.Equal(RoleConstants.Customer, audit.ActorRole);
        Assert.Equal(AuditEntityTypeConstants.User, audit.EntityType);
        Assert.Equal("10", audit.EntityId);
        Assert.Equal(AuditActionConstants.PasswordReset, audit.Action);
        Assert.Equal("10.0.0.11", audit.IpAddress);
        Assert.DoesNotContain("NewStrong@456", audit.NewValues ?? string.Empty);
        Assert.DoesNotContain(sentOtp!, audit.NewValues ?? string.Empty);

        // Replay must fail
        var replayEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            auth.ResetPasswordAsync(new ResetPasswordRequest
            {
                Email = "reset@test.com",
                OtpCode = sentOtp!,
                NewPassword = "Another@789",
                ConfirmNewPassword = "Another@789"
            }, default, "10.0.0.11"));
        Assert.Equal("Auth.OtpRemainingAttempts", replayEx.Error.Code);
    }

    [Fact]
    public async Task ResetPassword_SameAsOldPassword_ThrowsWithoutConsumingValidOtp()
    {
        await using var db = CreateDb();
        await SeedUserAsync(db, 11, "same@test.com", UserStatusConstants.Active);
        var (auth, otp, _, _) = CreateSut(db);

        var code = otp.GenerateAndStoreOtp("same@test.com", OtpConstants.Purposes.ForgotPassword);

        var ex = await Assert.ThrowsAsync<AppValidationException>(() =>
            auth.ResetPasswordAsync(new ResetPasswordRequest
            {
                Email = "same@test.com",
                OtpCode = code,
                NewPassword = "OldPass@123",
                ConfirmNewPassword = "OldPass@123"
            }));
        Assert.Equal(AuthErrors.NewPasswordSameAsOld.Code, ex.Error.Code);

        // OTP stays valid so user can choose a different password without resending mail
        Assert.True(otp.VerifyOtp("same@test.com", code, OtpConstants.Purposes.ForgotPassword));
    }

    [Fact]
    public async Task ResetPassword_AccountLockedAfterOtpIssued_RejectsAndInvalidatesOtp()
    {
        await using var db = CreateDb();
        var user = await SeedUserAsync(db, 12, "locklater@test.com", UserStatusConstants.Active);
        var (auth, otp, _, _) = CreateSut(db);

        var code = otp.GenerateAndStoreOtp("locklater@test.com", OtpConstants.Purposes.ForgotPassword);
        user.Status = UserStatusConstants.Locked;
        await db.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<AppValidationException>(() =>
            auth.ResetPasswordAsync(new ResetPasswordRequest
            {
                Email = "locklater@test.com",
                OtpCode = code,
                NewPassword = "NewPass@999",
                ConfirmNewPassword = "NewPass@999"
            }));

        Assert.Equal(AuthErrors.OtpInvalidOrExpired.Code, ex.Error.Code);
        Assert.False(otp.VerifyOtp("locklater@test.com", code, OtpConstants.Purposes.ForgotPassword));
    }

    [Fact]
    public async Task ResetPassword_MalformedOrEmptyExistingHash_AllowsResetSafely()
    {
        await using var db = CreateDb();
        await SeedUserAsync(db, 13, "legacy@test.com", UserStatusConstants.Active, passwordHash: string.Empty);
        var (auth, otp, _, _) = CreateSut(db);

        var code = otp.GenerateAndStoreOtp("legacy@test.com", OtpConstants.Purposes.ForgotPassword);

        await auth.ResetPasswordAsync(new ResetPasswordRequest
        {
            Email = "legacy@test.com",
            OtpCode = code,
            NewPassword = "BrandNew@123",
            ConfirmNewPassword = "BrandNew@123"
        });

        var updated = await db.Users.SingleAsync(u => u.Id == 13);
        Assert.True(BCrypt.Net.BCrypt.Verify("BrandNew@123", updated.PasswordHash));
    }

    [Fact]
    public async Task ResetPassword_PasswordMismatch_DoesNotConsumeOtpAttempt()
    {
        await using var db = CreateDb();
        await SeedUserAsync(db, 14, "typo@test.com", UserStatusConstants.Active);
        var (auth, otp, _, _) = CreateSut(db, new OtpSettings { MaxFailedAttempts = 5 });

        otp.GenerateAndStoreOtp("typo@test.com", OtpConstants.Purposes.ForgotPassword);

        var ex = await Assert.ThrowsAsync<AppValidationException>(() =>
            auth.ResetPasswordAsync(new ResetPasswordRequest
            {
                Email = "typo@test.com",
                OtpCode = "000000",
                NewPassword = "NewPass@123",
                ConfirmNewPassword = "Different@123"
            }));

        Assert.Equal(AuthErrors.NewPasswordMismatch.Code, ex.Error.Code);
        Assert.Equal(5, otp.GetRemainingAttempts("typo@test.com", OtpConstants.Purposes.ForgotPassword));
    }

    [Fact]
    public void Validators_RespectConfiguredCodeLength_WithoutHardcodingSix()
    {
        var customSettings = new OtpSettings { CodeLength = 8 };
        var verifyValidator = new VerifyOtpRequestValidator(customSettings);
        var resetValidator = new ResetPasswordRequestValidator(customSettings);

        Assert.False(verifyValidator.Validate(new VerifyOtpRequest { Email = "a@b.com", OtpCode = "123456" }).IsValid);
        Assert.True(verifyValidator.Validate(new VerifyOtpRequest { Email = "a@b.com", OtpCode = "12345678" }).IsValid);

        Assert.False(resetValidator.Validate(new ResetPasswordRequest
        {
            Email = "a@b.com",
            OtpCode = "123456",
            NewPassword = "Password1",
            ConfirmNewPassword = "Password1"
        }).IsValid);

        Assert.True(resetValidator.Validate(new ResetPasswordRequest
        {
            Email = "a@b.com",
            OtpCode = "12345678",
            NewPassword = "Password1",
            ConfirmNewPassword = "Password1"
        }).IsValid);
    }

    [Fact]
    public void OtpSettings_NonPositiveValues_FallbackToOtpConstants()
    {
        var invalid = new OtpSettings
        {
            ExpirationMinutes = 0,
            CodeLength = -2,
            ResendCooldownSeconds = 0,
            MaxFailedAttempts = -1,
            MaxRequestsPerHour = 0,
            RateLimitWindowMinutes = 0,
            LockoutMinutes = 0,
            MaxRequestsPerIpPerHour = 0
        };

        Assert.Equal(OtpConstants.DefaultExpirationMinutes, invalid.GetEffectiveExpirationMinutes());
        Assert.Equal(OtpConstants.DefaultCodeLength, invalid.GetEffectiveCodeLength());
        Assert.Equal(OtpConstants.DefaultResendCooldownSeconds, invalid.GetEffectiveResendCooldownSeconds());
        Assert.Equal(OtpConstants.DefaultMaxFailedAttempts, invalid.GetEffectiveMaxFailedAttempts());
        Assert.Equal(OtpConstants.DefaultMaxRequestsPerHour, invalid.GetEffectiveMaxRequestsPerHour());
        Assert.Equal(OtpConstants.DefaultRateLimitWindowMinutes, invalid.GetEffectiveRateLimitWindowMinutes());
        Assert.Equal(OtpConstants.DefaultLockoutMinutes, invalid.GetEffectiveLockoutMinutes());
        Assert.Equal(OtpConstants.DefaultMaxRequestsPerIpPerHour, invalid.GetEffectiveMaxRequestsPerIpPerHour());

        // Upper clamp avoids Int32 overflow in Math.Pow(10, length)
        var huge = new OtpSettings { CodeLength = 12 };
        Assert.Equal(OtpConstants.MaxCodeLength, huge.GetEffectiveCodeLength());
    }

    [Fact]
    public async Task AuthController_ForgotAndResetEndpoints_AreAllowAnonymous_AndReturnMetadata()
    {
        var forgotMethod = typeof(AuthController).GetMethod(nameof(AuthController.ForgotPassword));
        var resetMethod = typeof(AuthController).GetMethod(nameof(AuthController.ResetPassword));
        Assert.NotNull(forgotMethod?.GetCustomAttribute<AllowAnonymousAttribute>());
        Assert.NotNull(resetMethod?.GetCustomAttribute<AllowAnonymousAttribute>());

        var expected = new ForgotPasswordResponse(60, 10, 5, 60);
        var authMock = new Mock<IAuthService>();
        authMock.Setup(s => s.ForgotPasswordAsync(It.IsAny<ForgotPasswordRequest>(), It.IsAny<CancellationToken>(), It.IsAny<string?>()))
                .ReturnsAsync(expected);
        authMock.Setup(s => s.ResendOtpAsync(It.IsAny<ResendOtpRequest>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync("ok");

        var controller = new AuthController(
            authMock.Object,
            NullLogger<AuthController>.Instance,
            Options.Create(new OtpSettings { ResendCooldownSeconds = 0 }))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        var forgotAction = Assert.IsType<OkObjectResult>(
            await controller.ForgotPassword(new ForgotPasswordRequest { Email = "a@b.com" }, default));
        var forgotPayload = Assert.IsType<ApiResponse<ForgotPasswordResponse>>(forgotAction.Value);
        Assert.Equal(expected, forgotPayload.Data);

        // ResendOtp falls back cleanly to OtpConstants.DefaultResendCooldownSeconds when configured <= 0
        var resendAction = Assert.IsType<OkObjectResult>(
            await controller.ResendOtp(new ResendOtpRequest { Email = "a@b.com" }, default));
        var resendPayload = Assert.IsType<ApiResponse<ResendOtpResponse>>(resendAction.Value);
        Assert.Equal(OtpConstants.DefaultResendCooldownSeconds, resendPayload.Data!.CooldownSeconds);
    }

    private sealed class TrackingMemoryCache(IMemoryCache inner) : IMemoryCache
    {
        private readonly Dictionary<object, TimeSpan?> _expiries = new();

        public TimeSpan? LastRelativeExpiry(object key) =>
            _expiries.TryGetValue(key, out var value) ? value : null;

        public ICacheEntry CreateEntry(object key) =>
            new TrackingEntry(inner.CreateEntry(key), ttl => _expiries[key] = ttl);

        public void Remove(object key) => inner.Remove(key);

        public bool TryGetValue(object key, out object? value) => inner.TryGetValue(key, out value);

        public void Dispose() => inner.Dispose();

        private sealed class TrackingEntry(ICacheEntry wrapped, Action<TimeSpan?> onDispose) : ICacheEntry
        {
            public object Key => wrapped.Key;
            public object? Value { get => wrapped.Value; set => wrapped.Value = value; }
            public DateTimeOffset? AbsoluteExpiration { get => wrapped.AbsoluteExpiration; set => wrapped.AbsoluteExpiration = value; }
            public TimeSpan? AbsoluteExpirationRelativeToNow { get => wrapped.AbsoluteExpirationRelativeToNow; set => wrapped.AbsoluteExpirationRelativeToNow = value; }
            public TimeSpan? SlidingExpiration { get => wrapped.SlidingExpiration; set => wrapped.SlidingExpiration = value; }
            public IList<Microsoft.Extensions.Primitives.IChangeToken> ExpirationTokens => wrapped.ExpirationTokens;
            public IList<PostEvictionCallbackRegistration> PostEvictionCallbacks => wrapped.PostEvictionCallbacks;
            public CacheItemPriority Priority { get => wrapped.Priority; set => wrapped.Priority = value; }
            public long? Size { get => wrapped.Size; set => wrapped.Size = value; }

            public void Dispose()
            {
                onDispose(wrapped.AbsoluteExpirationRelativeToNow);
                wrapped.Dispose();
            }
        }
    }
}
