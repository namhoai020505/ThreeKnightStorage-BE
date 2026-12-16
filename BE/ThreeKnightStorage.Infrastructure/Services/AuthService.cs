using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ThreeKnightStorage.Application.DTOs;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Contracts.Auth;
using ThreeKnightStorage.Domain.Common;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Enums;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Persistence;

namespace ThreeKnightStorage.Infrastructure.Services;

public class AuthService : IAuthService
{
    private readonly ThreeKnightStorageDbContext _dbContext;
    private readonly IJwtTokenService _jwtTokenService;
    private readonly IEmailService _emailService;
    private readonly IOtpService _otpService;
    private readonly IGoogleAuthService _googleAuthService;
    private readonly OtpSettings _otpSettings;
    private readonly JwtSettings _jwtSettings;
    private readonly SecuritySettings _securitySettings;
    private readonly IAuthPayloadCryptoService? _payloadCryptoService;
    private readonly IMemoryCache? _memoryCache;
    private readonly ILogger<AuthService> _logger;

    public AuthService(
        ThreeKnightStorageDbContext dbContext,
        IJwtTokenService jwtTokenService,
        IEmailService emailService,
        IOtpService otpService,
        IGoogleAuthService googleAuthService,
        IOptions<OtpSettings> otpOptions,
        IOptions<JwtSettings> jwtOptions,
        ILogger<AuthService> logger,
        IAuthPayloadCryptoService? payloadCryptoService = null,
        IOptions<SecuritySettings>? securityOptions = null,
        IMemoryCache? memoryCache = null)
    {
        _dbContext = dbContext;
        _jwtTokenService = jwtTokenService;
        _emailService = emailService;
        _otpService = otpService;
        _googleAuthService = googleAuthService;
        _otpSettings = otpOptions.Value;
        _jwtSettings = jwtOptions.Value;
        _securitySettings = securityOptions?.Value ?? new SecuritySettings();
        _payloadCryptoService = payloadCryptoService;
        _memoryCache = memoryCache;
        _logger = logger;
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default, string? ipAddress = null, string? userAgent = null)
    {
        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var plainPassword = DecryptIncomingPassword(request.Password);

        var user = await _dbContext.Users
            .Include(u => u.CustomerProfile)
            .Include(u => u.EmployeeProfile)
            .Include(u => u.UserRoleUsers)
                .ThenInclude(ur => ur.Role)
            .FirstOrDefaultAsync(u => u.Email == normalizedEmail, cancellationToken);

        if (user == null)
        {
            await RecordLoginAsync(null, normalizedEmail, LoginHistoryResultConstants.Failed, ipAddress, userAgent, cancellationToken);
            throw AppException.FromError(AuthErrors.InvalidCredentials);
        }

        bool isPasswordValid = false;
        try
        {
            isPasswordValid = BCrypt.Net.BCrypt.Verify(plainPassword, user.PasswordHash);
        }
        catch
        {
            isPasswordValid = false;
        }

        if (!isPasswordValid)
        {
            await RecordLoginAsync(user.Id, normalizedEmail, LoginHistoryResultConstants.Failed, ipAddress, userAgent, cancellationToken);
            throw AppException.FromError(AuthErrors.InvalidCredentials);
        }

        if (string.Equals(user.Status, UserStatusConstants.Locked, StringComparison.OrdinalIgnoreCase))
        {
            await RecordLoginAsync(user.Id, normalizedEmail, LoginHistoryResultConstants.Locked, ipAddress, userAgent, cancellationToken);
            throw AppException.FromError(AuthErrors.AccountLocked);
        }

        if (string.Equals(user.Status, UserStatusConstants.Disabled, StringComparison.OrdinalIgnoreCase))
        {
            await RecordLoginAsync(user.Id, normalizedEmail, LoginHistoryResultConstants.Blocked, ipAddress, userAgent, cancellationToken);
            throw AppException.FromError(AuthErrors.AccountNotActivated);
        }

        var now = DateTimeOffset.UtcNow;
        user.LastLoginAt = now;
        user.UpdatedAt = now;
        _dbContext.LoginHistories.Add(BuildLoginHistory(user.Id, normalizedEmail, LoginHistoryResultConstants.Succeeded, ipAddress, userAgent, now));
        await _dbContext.SaveChangesAsync(cancellationToken);

        return await BuildAuthResponseAsync(user, cancellationToken, request.RememberMe);
    }

    public async Task<string> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken = default)
    {
        var normalizedEmail = request.Email.Trim().ToLowerInvariant();

        // 1. Anti-spam checks
        EnsureEmailOtpRequestAllowed(normalizedEmail, OtpConstants.Purposes.Register);

        var existingUser = await _dbContext.Users
            .Include(u => u.CustomerProfile)
            .FirstOrDefaultAsync(u => u.Email == normalizedEmail, cancellationToken);

        var normalizedIdentity = request.IdentityNumber?.Trim() ?? string.Empty;
        var normalizedPhone = request.PhoneNumber?.Trim() ?? string.Empty;

        if (!VietnamCccdValidator.TryValidate(normalizedIdentity, out var cccdValidation))
        {
            throw AppException.FromError(AuthErrors.InvalidIdentityNumberFormat(cccdValidation.ErrorMessage));
        }

        var cccdConflict = await _dbContext.CustomerProfiles
            .AnyAsync(cp => cp.IdentityNumber == normalizedIdentity && (existingUser == null || cp.UserId != existingUser.Id), cancellationToken);
        if (cccdConflict)
        {
            throw AppException.FromError(AuthErrors.IdentityNumberAlreadyInUse);
        }

        var plainPassword = DecryptIncomingPassword(request.Password);
        if (string.IsNullOrEmpty(plainPassword) || plainPassword.Length < AdminConstants.MinPasswordLength)
        {
            throw AppException.FromError(AuthErrors.PasswordTooShort);
        }

        var now = DateTimeOffset.UtcNow;
        var hashedPassword = BCrypt.Net.BCrypt.HashPassword(plainPassword);

        if (existingUser != null)
        {
            if (string.Equals(existingUser.Status, UserStatusConstants.Active, StringComparison.OrdinalIgnoreCase))
            {
                throw AppException.FromError(AuthErrors.EmailAlreadyInUse);
            }

            if (string.Equals(existingUser.Status, UserStatusConstants.Locked, StringComparison.OrdinalIgnoreCase))
            {
                throw AppException.FromError(AuthErrors.AccountLocked);
            }

            // Update existing unverified account with new registration details
            existingUser.PasswordHash = hashedPassword;
            existingUser.PhoneNumber = normalizedPhone;
            existingUser.UpdatedAt = now;

            if (existingUser.CustomerProfile != null)
            {
                existingUser.CustomerProfile.FullName = request.FullName.Trim();
                existingUser.CustomerProfile.IdentityNumber = normalizedIdentity;
                existingUser.CustomerProfile.UpdatedAt = now;
            }
            else
            {
                existingUser.CustomerProfile = new CustomerProfile
                {
                    FullName = request.FullName.Trim(),
                    IdentityNumber = normalizedIdentity,
                    CreatedAt = now,
                    UpdatedAt = now
                };
            }

            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        else
        {
            var customerRole = await _dbContext.Roles
                .FirstOrDefaultAsync(r => r.Code == RoleConstants.Customer, cancellationToken);

            var newUser = new User
            {
                Email = normalizedEmail,
                PhoneNumber = normalizedPhone,
                PasswordHash = hashedPassword,
                Status = UserStatusConstants.Disabled,
                CreatedAt = now,
                UpdatedAt = now
            };

            newUser.CustomerProfile = new CustomerProfile
            {
                FullName = request.FullName.Trim(),
                IdentityNumber = normalizedIdentity,
                CreatedAt = now,
                UpdatedAt = now
            };

            if (customerRole != null)
            {
                newUser.UserRoleUsers.Add(new UserRole
                {
                    Role = customerRole,
                    RoleId = customerRole.Id,
                    GrantedAt = now
                });
            }

            _dbContext.Users.Add(newUser);
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        // Generate and send OTP
        var expirationMinutes = _otpSettings.GetEffectiveExpirationMinutes();
        var otpCode = _otpService.GenerateAndStoreOtp(normalizedEmail, OtpConstants.Purposes.Register);
        await _emailService.SendOtpEmailAsync(
            normalizedEmail,
            request.FullName.Trim(),
            otpCode,
            expirationMinutes,
            cancellationToken);

        return "Registration successful! Verification OTP code has been sent to your email.";
    }

    public async Task<AuthResponse> VerifyOtpAsync(VerifyOtpRequest request, CancellationToken cancellationToken = default)
    {
        var normalizedEmail = request.Email.Trim().ToLowerInvariant();

        // 1. Lockout check
        if (_otpService.IsLockedOut(normalizedEmail, OtpConstants.Purposes.Register))
        {
            var remainingMin = _otpService.GetRemainingLockoutMinutes(normalizedEmail, OtpConstants.Purposes.Register);
            throw AppException.FromError(AuthErrors.OtpLockedOut(remainingMin));
        }

        // 2. Verify OTP
        var isValidOtp = _otpService.VerifyOtp(normalizedEmail, request.OtpCode, OtpConstants.Purposes.Register);
        if (!isValidOtp)
        {
            _otpService.RecordFailedAttempt(normalizedEmail, OtpConstants.Purposes.Register);
            if (_otpService.HasExceededMaxAttempts(normalizedEmail, OtpConstants.Purposes.Register))
            {
                throw AppException.FromError(AuthErrors.OtpMaxAttempts(
                    _otpSettings.GetEffectiveMaxFailedAttempts(),
                    _otpSettings.GetEffectiveLockoutMinutes()));
            }

            var remaining = _otpService.GetRemainingAttempts(normalizedEmail, OtpConstants.Purposes.Register);
            throw AppException.FromError(AuthErrors.OtpRemainingAttempts(remaining));
        }

        var user = await _dbContext.Users
            .Include(u => u.CustomerProfile)
            .Include(u => u.EmployeeProfile)
            .Include(u => u.UserRoleUsers)
                .ThenInclude(ur => ur.Role)
            .FirstOrDefaultAsync(u => u.Email == normalizedEmail, cancellationToken);

        if (user == null)
        {
            throw AppException.FromError(AuthErrors.UserNotFound);
        }

        var now = DateTimeOffset.UtcNow;
        user.Status = UserStatusConstants.Active;
        user.LastLoginAt = now;
        user.UpdatedAt = now;

        await _dbContext.SaveChangesAsync(cancellationToken);

        _otpService.InvalidateOtp(normalizedEmail, OtpConstants.Purposes.Register);

        return await BuildAuthResponseAsync(user, cancellationToken, request.RememberMe);
    }

    public async Task<string> ResendOtpAsync(ResendOtpRequest request, CancellationToken cancellationToken = default)
    {
        var normalizedEmail = request.Email.Trim().ToLowerInvariant();

        var user = await _dbContext.Users
            .Include(u => u.CustomerProfile)
            .Include(u => u.EmployeeProfile)
            .FirstOrDefaultAsync(u => u.Email == normalizedEmail, cancellationToken);

        if (user == null)
        {
            throw AppException.FromError(AuthErrors.UserNotFound);
        }

        if (string.Equals(user.Status, UserStatusConstants.Active, StringComparison.OrdinalIgnoreCase))
        {
            throw AppException.FromError(AuthErrors.AccountAlreadyActivated);
        }

        // Anti-spam checks
        EnsureEmailOtpRequestAllowed(normalizedEmail, OtpConstants.Purposes.Register);

        var fullName = user.CustomerProfile?.FullName ?? user.EmployeeProfile?.FullName ?? user.Email;
        var expirationMinutes = _otpSettings.GetEffectiveExpirationMinutes();
        var otpCode = _otpService.GenerateAndStoreOtp(normalizedEmail, OtpConstants.Purposes.Register);

        await _emailService.SendOtpEmailAsync(
            normalizedEmail,
            fullName,
            otpCode,
            expirationMinutes,
            cancellationToken);

        return "A new OTP code has been sent to your email.";
    }

    public async Task<AuthResponse> GoogleLoginAsync(GoogleLoginRequest request, CancellationToken cancellationToken = default, string? ipAddress = null, string? userAgent = null)
    {
        var googleUser = await _googleAuthService.ValidateIdTokenAsync(request.IdToken, cancellationToken);
        var normalizedEmail = googleUser.Email.Trim().ToLowerInvariant();

        var user = await _dbContext.Users
            .Include(u => u.CustomerProfile)
            .Include(u => u.EmployeeProfile)
            .Include(u => u.UserRoleUsers)
                .ThenInclude(ur => ur.Role)
            .FirstOrDefaultAsync(u => u.Email == normalizedEmail, cancellationToken);

        var now = DateTimeOffset.UtcNow;

        if (user == null)
        {
            var customerRole = await _dbContext.Roles
                .FirstOrDefaultAsync(r => r.Code == RoleConstants.Customer, cancellationToken);

            user = new User
            {
                Email = normalizedEmail,
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString("N")),
                Status = UserStatusConstants.Active,
                CreatedAt = now,
                UpdatedAt = now,
                LastLoginAt = now
            };

            user.CustomerProfile = new CustomerProfile
            {
                FullName = string.IsNullOrWhiteSpace(googleUser.Name) ? normalizedEmail : googleUser.Name.Trim(),
                CreatedAt = now,
                UpdatedAt = now
            };

            if (customerRole != null)
            {
                user.UserRoleUsers.Add(new UserRole
                {
                    Role = customerRole,
                    RoleId = customerRole.Id,
                    GrantedAt = now
                });
            }

            _dbContext.Users.Add(user);
            await _dbContext.SaveChangesAsync(cancellationToken);

            _dbContext.LoginHistories.Add(BuildLoginHistory(user.Id, normalizedEmail, LoginHistoryResultConstants.Succeeded, ipAddress, userAgent, now));
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        else
        {
            if (string.Equals(user.Status, UserStatusConstants.Locked, StringComparison.OrdinalIgnoreCase))
            {
                await RecordLoginAsync(user.Id, normalizedEmail, LoginHistoryResultConstants.Locked, ipAddress, userAgent, cancellationToken);
                throw AppException.FromError(AuthErrors.AccountLocked);
            }

            if (string.Equals(user.Status, UserStatusConstants.Disabled, StringComparison.OrdinalIgnoreCase))
            {
                // Google already verified the email
                user.Status = UserStatusConstants.Active;
            }

            user.LastLoginAt = now;
            user.UpdatedAt = now;
            _dbContext.LoginHistories.Add(BuildLoginHistory(user.Id, normalizedEmail, LoginHistoryResultConstants.Succeeded, ipAddress, userAgent, now));
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        return await BuildAuthResponseAsync(user, cancellationToken, request.RememberMe);
    }

    public async Task<AuthResponse> RefreshTokenAsync(RefreshTokenRequest request, CancellationToken cancellationToken = default)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            throw AppException.FromError(AuthErrors.RefreshTokenInvalid);
        }

        var payload = _jwtTokenService.ValidateRefreshToken(request.RefreshToken);
        if (payload is null)
        {
            throw AppException.FromError(AuthErrors.RefreshTokenInvalid);
        }

        var revokedKey = $"{AuthConstants.RevokedRefreshCacheKeyPrefix}{payload.TokenId}";
        if (_memoryCache is not null && _memoryCache.TryGetValue(revokedKey, out _))
        {
            throw AppException.FromError(AuthErrors.RefreshTokenInvalid);
        }

        var user = await _dbContext.Users
            .Include(u => u.CustomerProfile)
            .Include(u => u.EmployeeProfile)
            .Include(u => u.UserRoleUsers)
                .ThenInclude(ur => ur.Role)
            .FirstOrDefaultAsync(u => u.Id == payload.UserId, cancellationToken);

        if (user is null)
        {
            throw AppException.FromError(AuthErrors.RefreshTokenInvalid);
        }

        if (string.Equals(user.Status, UserStatusConstants.Locked, StringComparison.OrdinalIgnoreCase))
        {
            throw AppException.FromError(AuthErrors.AccountLocked);
        }

        if (!string.Equals(user.Status, UserStatusConstants.Active, StringComparison.OrdinalIgnoreCase))
        {
            throw AppException.FromError(AuthErrors.RefreshTokenInvalid);
        }

        var currentStamp = _jwtTokenService.ComputeSecurityStamp(user.PasswordHash);
        var expectedBytes = Encoding.UTF8.GetBytes(currentStamp);
        var actualBytes = Encoding.UTF8.GetBytes(payload.SecurityStamp);
        if (expectedBytes.Length != actualBytes.Length ||
            !CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes))
        {
            throw AppException.FromError(AuthErrors.RefreshTokenInvalid);
        }

        return await BuildAuthResponseAsync(user, cancellationToken, payload.RememberMe);
    }

    public Task LogoutAsync(LogoutRequest? request = null, CancellationToken cancellationToken = default)
    {
        if (_memoryCache is not null && !string.IsNullOrWhiteSpace(request?.RefreshToken))
        {
            var payload = _jwtTokenService.ValidateRefreshToken(request.RefreshToken);
            if (payload is not null)
            {
                var remaining = payload.ExpiresAt - DateTimeOffset.UtcNow;
                if (remaining > TimeSpan.Zero)
                {
                    _memoryCache.Set($"{AuthConstants.RevokedRefreshCacheKeyPrefix}{payload.TokenId}", true, remaining);
                }
            }
        }

        return Task.CompletedTask;
    }

    private static LoginHistory BuildLoginHistory(long? userId, string? email, string result, string? ipAddress, string? userAgent, DateTimeOffset occurredAt)
    {
        return new LoginHistory
        {
            UserId = userId,
            AttemptedEmail = Truncate(email, 255),
            Result = result,
            IpAddress = Truncate(ipAddress, 45),
            UserAgent = Truncate(userAgent, 255),
            OccurredAt = occurredAt
        };
    }

    /// <summary>
    /// Persists a login attempt. Failures are logged and swallowed so they never block authentication.
    /// </summary>
    private async Task RecordLoginAsync(long? userId, string? email, string result, string? ipAddress, string? userAgent, CancellationToken cancellationToken)
    {
        try
        {
            _dbContext.LoginHistories.Add(BuildLoginHistory(userId, email, result, ipAddress, userAgent, DateTimeOffset.UtcNow));
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to record login history for {Email}", email);
        }
    }

    private static string? Truncate(string? value, int maxLength)
        => value == null || value.Length <= maxLength ? value : value[..maxLength];

    public async Task<AuthUserDto> GetCurrentUserAsync(long userId, CancellationToken cancellationToken = default)
    {
        var user = await _dbContext.Users
            .Include(u => u.CustomerProfile)
            .Include(u => u.EmployeeProfile)
            .Include(u => u.UserRoleUsers)
                .ThenInclude(ur => ur.Role)
            .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);

        if (user == null)
        {
            throw AppException.FromError(AuthErrors.UserNotFound);
        }

        return await MapToUserDtoAsync(user, cancellationToken: cancellationToken);
    }

    public async Task<CustomerProfileDto> GetProfileAsync(long userId, CancellationToken cancellationToken = default)
    {
        var user = await _dbContext.Users
            .Include(u => u.CustomerProfile)
            .Include(u => u.EmployeeProfile)
            .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);

        if (user == null)
        {
            throw AppException.FromError(AuthErrors.UserNotFound);
        }

        return await BuildCustomerProfileDtoAsync(user, cancellationToken);
    }

    public async Task<CustomerProfileDto> UpdateProfileAsync(
        long userId,
        UpdateCustomerProfileRequest request,
        CancellationToken cancellationToken = default)
    {
        var user = await _dbContext.Users
            .Include(u => u.CustomerProfile)
            .Include(u => u.EmployeeProfile)
            .Include(u => u.UserRoleUsers).ThenInclude(ur => ur.Role)
            .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);

        if (user == null)
        {
            throw AppException.FromError(AuthErrors.UserNotFound);
        }

        var now = DateTimeOffset.UtcNow;
        var currentMonth = now.ToString("yyyy-MM");

        var userRoles = user.UserRoleUsers?
            .Select(ur => ur.Role.Code.ToLowerInvariant())
            .ToList() ?? new List<string>();

        bool isEmployee = userRoles.Any(r => r.Contains("staff") || r.Contains("manager") || r.Contains("admin"));

        // If Internal Staff / Manager / Admin: Họ tên and CCCD are managed by HR/Admin -> Read-only
        if (isEmployee)
        {
            if (!string.IsNullOrWhiteSpace(request.PhoneNumber))
            {
                user.PhoneNumber = request.PhoneNumber.Trim();
            }

            if (user.CustomerProfile != null)
            {
                if (request.Address != null)
                {
                    user.CustomerProfile.Address = string.IsNullOrWhiteSpace(request.Address) ? null : request.Address.Trim();
                }
                user.CustomerProfile.UpdatedAt = now;
            }

            user.UpdatedAt = now;
            await _dbContext.SaveChangesAsync(cancellationToken);
            return await BuildCustomerProfileDtoAsync(user, cancellationToken);
        }

        // Customer Logic
        if (user.CustomerProfile == null)
        {
            user.CustomerProfile = new CustomerProfile
            {
                UserId = user.Id,
                FullName = user.EmployeeProfile?.FullName ?? user.Email,
                ProfileEditMonth = currentMonth,
                ProfileEditCount = 0,
                CreatedAt = now,
                UpdatedAt = now
            };
        }

        var profile = user.CustomerProfile;

        // Enforce locked CCCD rule; allow first-time set for Google accounts with empty CCCD
        if (!string.IsNullOrWhiteSpace(request.IdentityNumber))
        {
            var trimmedCccd = request.IdentityNumber.Trim();
            if (!string.IsNullOrWhiteSpace(profile.IdentityNumber))
            {
                if (!string.Equals(trimmedCccd, profile.IdentityNumber.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    throw AppException.FromError(AuthErrors.IdentityNumberLocked);
                }
            }
            else
            {
                if (!VietnamCccdValidator.TryValidate(trimmedCccd, out var cccdValidation))
                {
                    throw AppException.FromError(AuthErrors.InvalidIdentityNumberFormat(cccdValidation.ErrorMessage));
                }

                var cccdConflict = await _dbContext.CustomerProfiles
                    .AnyAsync(cp => cp.IdentityNumber == trimmedCccd && cp.UserId != userId, cancellationToken);
                if (cccdConflict)
                {
                    throw AppException.FromError(AuthErrors.IdentityNumberAlreadyInUse);
                }
                profile.IdentityNumber = trimmedCccd;
            }
        }

        var newFullName = request.FullName.Trim();
        var newPhone = request.PhoneNumber.Trim();
        var nameOrPhoneChanged =
            !string.Equals(profile.FullName, newFullName, StringComparison.Ordinal) ||
            !string.Equals(user.PhoneNumber ?? string.Empty, newPhone, StringComparison.Ordinal);

        if (profile.ProfileEditMonth != currentMonth)
        {
            profile.ProfileEditMonth = currentMonth;
            profile.ProfileEditCount = 0;
        }

        if (nameOrPhoneChanged)
        {
            if (profile.ProfileEditCount >= 2)
            {
                throw AppException.FromError(AuthErrors.MonthlyProfileEditLimitReached);
            }

            profile.FullName = newFullName;
            user.PhoneNumber = newPhone;
            if (user.EmployeeProfile != null)
            {
                user.EmployeeProfile.FullName = newFullName;
                user.EmployeeProfile.UpdatedAt = now;
            }
            profile.ProfileEditCount += 1;
        }

        if (request.Address != null)
        {
            profile.Address = string.IsNullOrWhiteSpace(request.Address) ? null : request.Address.Trim();
        }

        if (request.EmergencyContactName != null)
        {
            profile.EmergencyContactName = string.IsNullOrWhiteSpace(request.EmergencyContactName) ? null : request.EmergencyContactName.Trim();
        }

        if (request.EmergencyContactPhone != null)
        {
            profile.EmergencyContactPhone = string.IsNullOrWhiteSpace(request.EmergencyContactPhone) ? null : request.EmergencyContactPhone.Trim();
        }

        profile.UpdatedAt = now;
        user.UpdatedAt = now;

        await _dbContext.SaveChangesAsync(cancellationToken);
        return await BuildCustomerProfileDtoAsync(user, cancellationToken);
    }

    public async Task ChangePasswordAsync(long userId, ChangePasswordRequest request, CancellationToken cancellationToken = default)
    {
        var currentPassword = DecryptIncomingPassword(request.CurrentPassword);
        var newPassword = DecryptIncomingPassword(request.NewPassword);
        var confirmNewPassword = DecryptIncomingPassword(request.ConfirmNewPassword);

        ValidateNewPasswordFormat(newPassword, confirmNewPassword);

        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user == null)
        {
            throw AppException.FromError(AuthErrors.UserNotFound);
        }

        if (!TryVerifyPasswordHash(currentPassword, user.PasswordHash))
        {
            throw AppException.FromError(AuthErrors.CurrentPasswordIncorrect);
        }

        if (TryVerifyPasswordHash(newPassword, user.PasswordHash))
        {
            throw AppException.FromError(AuthErrors.NewPasswordSameAsOld);
        }

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(newPassword);
        user.UpdatedAt = DateTimeOffset.UtcNow;
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<ForgotPasswordResponse> ForgotPasswordAsync(
        ForgotPasswordRequest request,
        CancellationToken cancellationToken = default,
        string? ipAddress = null)
    {
        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var windowMinutes = _otpSettings.GetEffectiveRateLimitWindowMinutes();
        var maxPerHour = _otpSettings.GetEffectiveMaxRequestsPerHour();
        var maxPerIpPerHour = _otpSettings.GetEffectiveMaxRequestsPerIpPerHour();
        var cooldownSeconds = _otpSettings.GetEffectiveResendCooldownSeconds();
        var expirationMinutes = _otpSettings.GetEffectiveExpirationMinutes();

        if (_otpService.HasExceededIpHourlyLimit(ipAddress))
        {
            var retryAfterMin = _otpService.GetRemainingIpHourlyWindowMinutes(ipAddress);
            throw AppException.FromError(AuthErrors.OtpIpHourlyLimitExceeded(maxPerIpPerHour, windowMinutes, retryAfterMin));
        }

        EnsureEmailOtpRequestAllowed(normalizedEmail, OtpConstants.Purposes.ForgotPassword);

        var user = await _dbContext.Users
            .AsNoTracking()
            .Include(u => u.CustomerProfile)
            .Include(u => u.EmployeeProfile)
            .FirstOrDefaultAsync(u => u.Email == normalizedEmail, cancellationToken);

        _otpService.RecordIpRequest(ipAddress);

        var response = new ForgotPasswordResponse(cooldownSeconds, expirationMinutes, maxPerHour, windowMinutes);

        // Anti-enumeration: always apply identical cooldown/hourly throttling even when the account does not exist
        // or is locked/disabled, without storing a valid OTP or sending an email.
        if (user == null || !string.Equals(user.Status, UserStatusConstants.Active, StringComparison.OrdinalIgnoreCase))
        {
            _otpService.RecordRequestThrottle(normalizedEmail, OtpConstants.Purposes.ForgotPassword);
            _logger.LogInformation("Ignored password reset OTP email request for missing or non-active account.");
            return response;
        }

        var fullName = user.CustomerProfile?.FullName ?? user.EmployeeProfile?.FullName ?? user.Email;
        var otpCode = _otpService.GenerateAndStoreOtp(normalizedEmail, OtpConstants.Purposes.ForgotPassword);

        try
        {
            await _emailService.SendPasswordResetOtpEmailAsync(
                normalizedEmail,
                fullName,
                otpCode,
                expirationMinutes,
                cancellationToken);
        }
        catch
        {
            // Prevent orphaned OTP codes from lingering in cache if SMTP delivery fails; keep throttle intact.
            _otpService.InvalidateOtp(normalizedEmail, OtpConstants.Purposes.ForgotPassword);
            throw;
        }

        return response;
    }

    public async Task ResetPasswordAsync(
        ResetPasswordRequest request,
        CancellationToken cancellationToken = default,
        string? ipAddress = null)
    {
        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var newPassword = DecryptIncomingPassword(request.NewPassword);
        var confirmNewPassword = DecryptIncomingPassword(request.ConfirmNewPassword);

        // Validate new password format before consuming/counting OTP attempts.
        ValidateNewPasswordFormat(newPassword, confirmNewPassword);

        if (_otpService.IsLockedOut(normalizedEmail, OtpConstants.Purposes.ForgotPassword))
        {
            var remainingMin = _otpService.GetRemainingLockoutMinutes(normalizedEmail, OtpConstants.Purposes.ForgotPassword);
            throw AppException.FromError(AuthErrors.OtpLockedOut(remainingMin));
        }

        var isValidOtp = _otpService.VerifyOtp(normalizedEmail, request.OtpCode, OtpConstants.Purposes.ForgotPassword);
        if (!isValidOtp)
        {
            _otpService.RecordFailedAttempt(normalizedEmail, OtpConstants.Purposes.ForgotPassword);
            if (_otpService.HasExceededMaxAttempts(normalizedEmail, OtpConstants.Purposes.ForgotPassword))
            {
                throw AppException.FromError(AuthErrors.OtpMaxAttempts(
                    _otpSettings.GetEffectiveMaxFailedAttempts(),
                    _otpSettings.GetEffectiveLockoutMinutes()));
            }

            var remaining = _otpService.GetRemainingAttempts(normalizedEmail, OtpConstants.Purposes.ForgotPassword);
            throw AppException.FromError(AuthErrors.OtpRemainingAttempts(remaining));
        }

        var user = await _dbContext.Users
            .Include(u => u.UserRoleUsers)
                .ThenInclude(ur => ur.Role)
            .FirstOrDefaultAsync(u => u.Email == normalizedEmail, cancellationToken);

        if (user == null || !string.Equals(user.Status, UserStatusConstants.Active, StringComparison.OrdinalIgnoreCase))
        {
            _otpService.InvalidateOtp(normalizedEmail, OtpConstants.Purposes.ForgotPassword);
            throw AppException.FromError(AuthErrors.OtpInvalidOrExpired);
        }

        if (TryVerifyPasswordHash(newPassword, user.PasswordHash))
        {
            throw AppException.FromError(AuthErrors.NewPasswordSameAsOld);
        }

        var now = DateTimeOffset.UtcNow;
        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(newPassword);
        user.UpdatedAt = now;

        var primaryRole = user.UserRoleUsers
            .Select(ur => ur.Role?.Code)
            .FirstOrDefault(code => !string.IsNullOrWhiteSpace(code));

        _dbContext.AuditLogs.Add(new AuditLog
        {
            ActorUserId = user.Id,
            ActorRole = primaryRole,
            EntitySchema = AdminConstants.DefaultAuditSchema,
            EntityType = AuditEntityTypeConstants.User,
            EntityId = user.Id.ToString(),
            Action = AuditActionConstants.PasswordReset,
            OldValues = null,
            NewValues = "{\"method\":\"email_otp\"}",
            IpAddress = Truncate(ipAddress, 45),
            OccurredAt = now
        });

        await _dbContext.SaveChangesAsync(cancellationToken);

        _otpService.InvalidateOtp(normalizedEmail, OtpConstants.Purposes.ForgotPassword);
    }

    private void EnsureEmailOtpRequestAllowed(string normalizedEmail, string purpose)
    {
        if (_otpService.IsLockedOut(normalizedEmail, purpose))
        {
            var remainingMin = _otpService.GetRemainingLockoutMinutes(normalizedEmail, purpose);
            throw AppException.FromError(AuthErrors.OtpLockedOut(remainingMin));
        }

        if (_otpService.IsInCooldown(normalizedEmail, purpose))
        {
            var cooldown = _otpService.GetRemainingCooldownSeconds(normalizedEmail, purpose);
            throw AppException.FromError(AuthErrors.OtpCooldown(cooldown));
        }

        if (_otpService.HasExceededHourlyLimit(normalizedEmail, purpose))
        {
            var retryAfterMin = _otpService.GetRemainingHourlyWindowMinutes(normalizedEmail, purpose);
            throw AppException.FromError(AuthErrors.OtpHourlyLimitExceeded(
                _otpSettings.GetEffectiveMaxRequestsPerHour(),
                _otpSettings.GetEffectiveRateLimitWindowMinutes(),
                retryAfterMin));
        }
    }

    private static void ValidateNewPasswordFormat(string? newPassword, string? confirmNewPassword)
    {
        if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < AdminConstants.MinPasswordLength)
        {
            throw AppException.FromError(AuthErrors.PasswordTooShort);
        }

        if (!string.Equals(newPassword, confirmNewPassword, StringComparison.Ordinal))
        {
            throw AppException.FromError(AuthErrors.NewPasswordMismatch);
        }
    }

    private static bool TryVerifyPasswordHash(string? plainPassword, string? passwordHash)
    {
        if (string.IsNullOrEmpty(plainPassword) || string.IsNullOrWhiteSpace(passwordHash))
        {
            return false;
        }

        try
        {
            return BCrypt.Net.BCrypt.Verify(plainPassword, passwordHash);
        }
        catch (BCrypt.Net.SaltParseException)
        {
            return false;
        }
    }

    private async Task<CustomerProfileDto> BuildCustomerProfileDtoAsync(User user, CancellationToken cancellationToken)
    {
        var currentMonth = DateTimeOffset.UtcNow.ToString("yyyy-MM");
        var profile = user.CustomerProfile;
        var editsUsed = profile != null && profile.ProfileEditMonth == currentMonth
            ? profile.ProfileEditCount
            : 0;
        var debtItems = await GetNegativeDebtInvoicesAsync(user.Id, cancellationToken);
        var totalNegativeDebt = debtItems.Sum(d => d.OutstandingAmount);

        // Fetch employee assignment details if employee
        string? employeeCode = user.EmployeeProfile?.EmployeeCode;
        string? assignedFacilityName = null;
        long? assignedFacilityId = null;

        var assignment = await _dbContext.StaffFacilityAssignments
            .AsNoTracking()
            .Include(sfa => sfa.Facility)
            .Where(sfa => sfa.EmployeeId == user.Id)
            .OrderByDescending(sfa => sfa.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (assignment != null)
        {
            assignedFacilityName = assignment.Facility?.Name;
            assignedFacilityId = assignment.FacilityId;
        }

        // Fetch last login history
        var lastLogin = await _dbContext.LoginHistories
            .AsNoTracking()
            .Where(lh => lh.UserId == user.Id && lh.Result == "SUCCESS")
            .OrderByDescending(lh => lh.OccurredAt)
            .FirstOrDefaultAsync(cancellationToken);

        var lastLoginAt = lastLogin?.OccurredAt ?? user.LastLoginAt;
        var lastLoginIp = lastLogin?.IpAddress ?? SecurityConstants.DefaultFallbackIpAddress;

        return new CustomerProfileDto(
            UserId: user.Id,
            Email: user.Email,
            FullName: profile?.FullName ?? user.EmployeeProfile?.FullName ?? user.Email,
            PhoneNumber: user.PhoneNumber,
            IdentityNumber: profile?.IdentityNumber,
            Address: profile?.Address,
            IdentityNumberLocked: !string.IsNullOrWhiteSpace(profile?.IdentityNumber),
            CurrentEditMonth: currentMonth,
            EditsUsedThisMonth: editsUsed,
            MaxEditsPerMonth: 2,
            RemainingEditsThisMonth: Math.Max(0, 2 - editsUsed),
            HasNegativeDepositDebt: debtItems.Count > 0,
            TotalNegativeDebtAmount: totalNegativeDebt,
            NegativeDebtInvoices: debtItems,
            EmployeeCode: employeeCode,
            AssignedFacilityName: assignedFacilityName,
            AssignedFacilityId: assignedFacilityId,
            EmergencyContactName: profile?.EmergencyContactName,
            EmergencyContactPhone: profile?.EmergencyContactPhone,
            CompanyName: null,
            TaxId: null,
            InvoiceAddress: null,
            LastLoginAt: lastLoginAt,
            LastLoginIp: lastLoginIp);
    }

    private async Task<List<NegativeDebtInvoiceItemDto>> GetNegativeDebtInvoicesAsync(long userId, CancellationToken cancellationToken)
    {
        var negativeAgreements = await _dbContext.RentalAgreements
            .AsNoTracking()
            .Include(a => a.Facility)
            .Include(a => a.UnitAllocations)
                .ThenInclude(ua => ua.StorageUnit)
            .Include(a => a.Invoices)
            .Where(a => a.CustomerId == userId && a.DepositBalance < 0)
            .ToListAsync(cancellationToken);

        if (negativeAgreements.Count == 0)
        {
            return new List<NegativeDebtInvoiceItemDto>();
        }

        return negativeAgreements.Select(a =>
        {
            var unitCode = a.UnitAllocations
                .OrderByDescending(u => u.Id)
                .FirstOrDefault()?.StorageUnit?.UnitCode ?? "N/A";
            var unpaidDeficitInv = a.Invoices
                .Where(i => i.Status != InvoiceStatusConstants.Paid && i.Status != InvoiceStatusConstants.Voided)
                .OrderByDescending(i => i.Id)
                .FirstOrDefault();
            var outstanding = unpaidDeficitInv != null
                ? Math.Max(0m, unpaidDeficitInv.TotalAmount - unpaidDeficitInv.PaidAmount)
                : Math.Abs(a.DepositBalance);

            return new NegativeDebtInvoiceItemDto(
                AgreementId: a.Id,
                AgreementNo: a.AgreementNo,
                UnitCode: unitCode,
                FacilityName: a.Facility?.Name ?? "Chi nhánh",
                NegativeBalance: a.DepositBalance,
                DeficitInvoiceId: unpaidDeficitInv?.Id,
                DeficitInvoiceNo: unpaidDeficitInv?.InvoiceNo,
                OutstandingAmount: outstanding);
        }).Where(x => x.OutstandingAmount > 0).ToList();
    }

    private async Task<(bool HasOverdue, decimal TotalAmount, int AgreementCount)> GetOverdueRentSummaryAsync(
        long userId,
        CancellationToken cancellationToken)
    {
        var utcToday = DateOnly.FromDateTime(DateTime.UtcNow);
        var overdueAgreements = await _dbContext.RentalAgreements
            .AsNoTracking()
            .Include(a => a.Invoices)
            .Where(a => a.CustomerId == userId
                        && (a.Status == RentalAgreementStatusConstants.Overdue
                            || a.Status == RentalAgreementStatusConstants.Defaulted
                            || a.Invoices.Any(i =>
                                (i.Status == InvoiceStatusConstants.Overdue
                                 || ((i.Status == InvoiceStatusConstants.Open || i.Status == InvoiceStatusConstants.PartiallyPaid) && i.DueDate < utcToday))
                                && i.TotalAmount > i.PaidAmount)))
            .ToListAsync(cancellationToken);

        if (overdueAgreements.Count == 0)
            return (false, 0m, 0);

        decimal totalAmount = 0m;
        foreach (var ag in overdueAgreements)
        {
            var invDebt = ag.Invoices
                .Where(i => i.Status is InvoiceStatusConstants.Overdue or InvoiceStatusConstants.Open or InvoiceStatusConstants.PartiallyPaid
                            && (i.Status == InvoiceStatusConstants.Overdue || i.DueDate < utcToday)
                            && i.TotalAmount > i.PaidAmount)
                .Sum(i => Math.Max(0m, i.TotalAmount - i.PaidAmount));
            totalAmount += invDebt > 0 ? invDebt : ag.MonthlyRateSnapshot;
        }

        return (true, totalAmount, overdueAgreements.Count);
    }

    private async Task<AuthResponse> BuildAuthResponseAsync(User user, CancellationToken cancellationToken, bool rememberMe = true)
    {
        var rawRoles = ExtractRawRoles(user);
        var fullName = user.CustomerProfile?.FullName ?? user.EmployeeProfile?.FullName ?? user.Email;
        var token = _jwtTokenService.GenerateToken(user, rawRoles, fullName);
        var refreshToken = _jwtTokenService.GenerateRefreshToken(user, rememberMe, out var refreshDays) ?? string.Empty;
        if (refreshDays <= 0)
        {
            refreshDays = rememberMe
                ? (_jwtSettings.RememberMeRefreshTokenDays > 0 ? _jwtSettings.RememberMeRefreshTokenDays : AuthConstants.DefaultRememberMeRefreshTokenDays)
                : (_jwtSettings.RefreshTokenDays > 0 ? _jwtSettings.RefreshTokenDays : AuthConstants.DefaultRefreshTokenDays);
        }

        return new AuthResponse
        {
            AccessToken = token,
            RefreshToken = refreshToken,
            TokenType = AuthConstants.BearerTokenType,
            ExpiresInMinutes = _jwtSettings.AccessTokenMinutes > 0 ? _jwtSettings.AccessTokenMinutes : AuthConstants.DefaultAccessTokenMinutes,
            RefreshTokenExpiresInDays = refreshDays,
            RememberMe = rememberMe,
            User = await MapToUserDtoAsync(user, rawRoles, fullName, cancellationToken)
        };
    }

    private async Task<AuthUserDto> MapToUserDtoAsync(
        User user,
        List<string>? rawRoles = null,
        string? fullName = null,
        CancellationToken cancellationToken = default)
    {
        rawRoles ??= ExtractRawRoles(user);
        var canonicalRoles = rawRoles
            .Select(r => EnumDbMapper.TryParseRoleCode(r, out var parsed) ? parsed.ToString() : r)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var permissions = CapabilitiesService.ResolvePermissionsForRoles(rawRoles);
        var now = DateTimeOffset.UtcNow;
        var assignedFacilityIds = canonicalRoles.Any(r =>
                r.Equals("Staff", StringComparison.OrdinalIgnoreCase))
            ? await _dbContext.StaffFacilityAssignments
                .AsNoTracking()
                .Where(a => a.EmployeeId == user.Id && a.StartsAt <= now && (a.EndsAt == null || a.EndsAt > now))
                .Select(a => a.FacilityId)
                .Distinct()
                .ToListAsync(cancellationToken)
            : canonicalRoles.Any(r =>
                r.Equals("Manager", StringComparison.OrdinalIgnoreCase) ||
                r.Equals("Admin", StringComparison.OrdinalIgnoreCase))
                ? await _dbContext.Facilities
                    .AsNoTracking()
                    .Select(f => f.Id)
                    .ToListAsync(cancellationToken)
                : new List<long>();

        fullName ??= user.CustomerProfile?.FullName ?? user.EmployeeProfile?.FullName ?? user.Email;

        var currentMonth = now.ToString("yyyy-MM");
        var editsUsed = user.CustomerProfile != null && user.CustomerProfile.ProfileEditMonth == currentMonth
            ? user.CustomerProfile.ProfileEditCount
            : 0;
        var debtItems = canonicalRoles.Any(r => r.Equals("Customer", StringComparison.OrdinalIgnoreCase))
            ? await GetNegativeDebtInvoicesAsync(user.Id, cancellationToken)
            : new List<NegativeDebtInvoiceItemDto>();

        var overdueSummary = canonicalRoles.Any(r => r.Equals("Customer", StringComparison.OrdinalIgnoreCase))
            ? await GetOverdueRentSummaryAsync(user.Id, cancellationToken)
            : (HasOverdue: false, TotalAmount: 0m, AgreementCount: 0);

        var identityNumber = _securitySettings.MaskIdentityNumberInAuthResponse
            ? MaskIdentityNumber(user.CustomerProfile?.IdentityNumber)
            : user.CustomerProfile?.IdentityNumber;

        return new AuthUserDto
        {
            Id = user.Id,
            Email = user.Email,
            FullName = fullName,
            PhoneNumber = user.PhoneNumber,
            IdentityNumber = identityNumber,
            Address = user.CustomerProfile?.Address,
            EditsUsedThisMonth = editsUsed,
            RemainingEditsThisMonth = Math.Max(0, 2 - editsUsed),
            HasNegativeDepositDebt = debtItems.Count > 0,
            TotalNegativeDebtAmount = debtItems.Sum(d => d.OutstandingAmount),
            NegativeDebtInvoices = debtItems,
            HasOverdueRentDebt = overdueSummary.HasOverdue,
            TotalOverdueRentAmount = overdueSummary.TotalAmount,
            OverdueAgreementCount = overdueSummary.AgreementCount,
            Roles = canonicalRoles,
            Permissions = permissions,
            AssignedFacilityIds = assignedFacilityIds,
            Status = user.Status
        };
    }

    private string DecryptIncomingPassword(string rawPassword) =>
        _payloadCryptoService is null
            ? rawPassword
            : _payloadCryptoService.DecryptPassword(rawPassword);

    internal static string? MaskIdentityNumber(string? identityNumber)
    {
        if (string.IsNullOrWhiteSpace(identityNumber))
            return null;

        var trimmed = identityNumber.Trim();
        var visible = SecurityConstants.IdentityNumberVisibleSuffixLength;
        if (trimmed.Length <= visible)
            return new string('*', trimmed.Length);

        return string.Concat(new string('*', trimmed.Length - visible), trimmed[^visible..]);
    }

    private static List<string> ExtractRawRoles(User user)
    {
        var roles = user.UserRoleUsers
            .Where(ur => ur.Role != null)
            .Select(ur => ur.Role.Code)
            .ToList();

        if (roles.Count == 0)
            roles.Add(RoleConstants.Customer);

        return roles;
    }
}
