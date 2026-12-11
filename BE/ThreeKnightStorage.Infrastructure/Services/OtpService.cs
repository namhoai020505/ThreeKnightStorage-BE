using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Infrastructure.Services;

public class OtpService : IOtpService
{
    private static readonly object CounterSync = new();

    private readonly IMemoryCache _cache;
    private readonly OtpSettings _otpSettings;

    private sealed record WindowCounter(int Count, DateTimeOffset ExpiresAt);

    public OtpService(IMemoryCache cache, IOptions<OtpSettings> otpOptions)
    {
        _cache = cache;
        _otpSettings = otpOptions.Value;
    }

    private static string Normalize(string value) => value.Trim().ToLowerInvariant();

    private static string NormalizePurpose(string? purpose) =>
        string.IsNullOrWhiteSpace(purpose)
            ? OtpConstants.Purposes.Register
            : purpose.Trim().ToLowerInvariant();

    private static string GetOtpKey(string email, string purpose) =>
        $"{OtpConstants.CacheKeyPrefixes.Otp}:{NormalizePurpose(purpose)}:{Normalize(email)}";

    private static string GetFailedKey(string email, string purpose) =>
        $"{OtpConstants.CacheKeyPrefixes.Failed}:{NormalizePurpose(purpose)}:{Normalize(email)}";

    private static string GetLockoutKey(string email, string purpose) =>
        $"{OtpConstants.CacheKeyPrefixes.Lockout}:{NormalizePurpose(purpose)}:{Normalize(email)}";

    // Cooldown and hourly inbox quota are shared across OTP purposes to prevent alternating flows to double email spam.
    private static string GetCooldownKey(string email) =>
        $"{OtpConstants.CacheKeyPrefixes.Cooldown}:{Normalize(email)}";

    private static string GetHourlyKey(string email) =>
        $"{OtpConstants.CacheKeyPrefixes.Hourly}:{Normalize(email)}";

    private static string GetIpHourlyKey(string ipAddress) =>
        $"{OtpConstants.CacheKeyPrefixes.IpHourly}:{Normalize(ipAddress)}";

    public bool IsLockedOut(string email, string purpose = OtpConstants.Purposes.Register)
    {
        if (_cache.TryGetValue<DateTimeOffset>(GetLockoutKey(email, purpose), out var lockoutUntil))
        {
            return DateTimeOffset.UtcNow < lockoutUntil;
        }
        return false;
    }

    public int GetRemainingLockoutMinutes(string email, string purpose = OtpConstants.Purposes.Register)
    {
        if (_cache.TryGetValue<DateTimeOffset>(GetLockoutKey(email, purpose), out var lockoutUntil))
        {
            var remaining = lockoutUntil - DateTimeOffset.UtcNow;
            return remaining.TotalMinutes > 0 ? (int)Math.Ceiling(remaining.TotalMinutes) : 0;
        }
        return 0;
    }

    public bool IsInCooldown(string email, string purpose = OtpConstants.Purposes.Register)
    {
        if (_cache.TryGetValue<DateTimeOffset>(GetCooldownKey(email), out var cooldownUntil))
        {
            return DateTimeOffset.UtcNow < cooldownUntil;
        }
        return false;
    }

    public int GetRemainingCooldownSeconds(string email, string purpose = OtpConstants.Purposes.Register)
    {
        if (_cache.TryGetValue<DateTimeOffset>(GetCooldownKey(email), out var cooldownUntil))
        {
            var remaining = cooldownUntil - DateTimeOffset.UtcNow;
            return remaining.TotalSeconds > 0 ? (int)Math.Ceiling(remaining.TotalSeconds) : 0;
        }
        return 0;
    }

    public bool HasExceededHourlyLimit(string email, string purpose = OtpConstants.Purposes.Register)
    {
        return HasExceededFixedWindow(GetHourlyKey(email), _otpSettings.GetEffectiveMaxRequestsPerHour());
    }

    public int GetRemainingHourlyWindowMinutes(string email, string purpose = OtpConstants.Purposes.Register)
    {
        return GetRemainingWindowMinutes(GetHourlyKey(email));
    }

    public bool HasExceededIpHourlyLimit(string? ipAddress)
    {
        if (string.IsNullOrWhiteSpace(ipAddress))
        {
            return false;
        }

        return HasExceededFixedWindow(GetIpHourlyKey(ipAddress), _otpSettings.GetEffectiveMaxRequestsPerIpPerHour());
    }

    public int GetRemainingIpHourlyWindowMinutes(string? ipAddress)
    {
        if (string.IsNullOrWhiteSpace(ipAddress))
        {
            return 0;
        }

        return GetRemainingWindowMinutes(GetIpHourlyKey(ipAddress));
    }

    public void RecordIpRequest(string? ipAddress)
    {
        if (string.IsNullOrWhiteSpace(ipAddress))
        {
            return;
        }

        IncrementFixedWindow(GetIpHourlyKey(ipAddress));
    }

    public void RecordRequestThrottle(string email, string purpose = OtpConstants.Purposes.Register)
    {
        var normEmail = Normalize(email);
        var cooldownSec = _otpSettings.GetEffectiveResendCooldownSeconds();
        var cooldownUntil = DateTimeOffset.UtcNow.AddSeconds(cooldownSec);

        lock (CounterSync)
        {
            _cache.Set(GetCooldownKey(normEmail), cooldownUntil, TimeSpan.FromSeconds(cooldownSec));
            IncrementFixedWindowUnsafe(GetHourlyKey(normEmail));
        }
    }

    public string GenerateAndStoreOtp(string email, string purpose = OtpConstants.Purposes.Register)
    {
        var normEmail = Normalize(email);
        var normPurpose = NormalizePurpose(purpose);

        // 1. Generate cryptographically secure numeric code
        var length = _otpSettings.GetEffectiveCodeLength();
        var min = (int)Math.Pow(10, length - 1);
        var max = (int)Math.Pow(10, length);
        var code = RandomNumberGenerator.GetInt32(min, max).ToString($"D{length}");
        var expiration = TimeSpan.FromMinutes(_otpSettings.GetEffectiveExpirationMinutes());

        var cooldownSec = _otpSettings.GetEffectiveResendCooldownSeconds();
        var cooldownUntil = DateTimeOffset.UtcNow.AddSeconds(cooldownSec);

        lock (CounterSync)
        {
            _cache.Set(GetOtpKey(normEmail, normPurpose), code, expiration);

            // 2. Set resend cooldown
            _cache.Set(GetCooldownKey(normEmail), cooldownUntil, TimeSpan.FromSeconds(cooldownSec));

            // 3. Increment fixed-window hourly counter (preserves original window expiry)
            IncrementFixedWindowUnsafe(GetHourlyKey(normEmail));

            // 4. Reset failed attempts for the newly issued code
            _cache.Remove(GetFailedKey(normEmail, normPurpose));
        }

        return code;
    }

    public bool VerifyOtp(string email, string otpCode, string purpose = OtpConstants.Purposes.Register)
    {
        if (string.IsNullOrWhiteSpace(otpCode))
        {
            return false;
        }

        var normEmail = Normalize(email);
        if (_cache.TryGetValue<string>(GetOtpKey(normEmail, purpose), out var storedCode) &&
            !string.IsNullOrWhiteSpace(storedCode))
        {
            var expectedBytes = Encoding.UTF8.GetBytes(storedCode.Trim());
            var providedBytes = Encoding.UTF8.GetBytes(otpCode.Trim());
            return expectedBytes.Length == providedBytes.Length
                && CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes);
        }

        return false;
    }

    public int RecordFailedAttempt(string email, string purpose = OtpConstants.Purposes.Register)
    {
        var normEmail = Normalize(email);
        var normPurpose = NormalizePurpose(purpose);
        var failedKey = GetFailedKey(normEmail, normPurpose);
        var expiration = TimeSpan.FromMinutes(_otpSettings.GetEffectiveExpirationMinutes());
        var maxAttempts = _otpSettings.GetEffectiveMaxFailedAttempts();

        lock (CounterSync)
        {
            var attempts = 1;
            if (_cache.TryGetValue<int>(failedKey, out var existing))
            {
                attempts = existing + 1;
            }

            _cache.Set(failedKey, attempts, expiration);

            if (attempts >= maxAttempts)
            {
                _cache.Remove(GetOtpKey(normEmail, normPurpose));

                var lockoutMin = _otpSettings.GetEffectiveLockoutMinutes();
                _cache.Set(
                    GetLockoutKey(normEmail, normPurpose),
                    DateTimeOffset.UtcNow.AddMinutes(lockoutMin),
                    TimeSpan.FromMinutes(lockoutMin));
            }

            return attempts;
        }
    }

    public bool HasExceededMaxAttempts(string email, string purpose = OtpConstants.Purposes.Register)
    {
        var normEmail = Normalize(email);
        if (IsLockedOut(normEmail, purpose))
        {
            return true;
        }

        var maxAttempts = _otpSettings.GetEffectiveMaxFailedAttempts();
        if (_cache.TryGetValue<int>(GetFailedKey(normEmail, purpose), out var count))
        {
            return count >= maxAttempts;
        }

        return false;
    }

    public int GetRemainingAttempts(string email, string purpose = OtpConstants.Purposes.Register)
    {
        var normEmail = Normalize(email);
        if (IsLockedOut(normEmail, purpose))
        {
            return 0;
        }

        var maxAttempts = _otpSettings.GetEffectiveMaxFailedAttempts();
        if (_cache.TryGetValue<int>(GetFailedKey(normEmail, purpose), out var count))
        {
            return Math.Max(0, maxAttempts - count);
        }

        return maxAttempts;
    }

    public void InvalidateOtp(string email, string purpose = OtpConstants.Purposes.Register)
    {
        var normEmail = Normalize(email);
        var normPurpose = NormalizePurpose(purpose);
        _cache.Remove(GetOtpKey(normEmail, normPurpose));
        _cache.Remove(GetFailedKey(normEmail, normPurpose));
    }

    private bool HasExceededFixedWindow(string key, int limit)
    {
        var now = DateTimeOffset.UtcNow;
        lock (CounterSync)
        {
            if (_cache.TryGetValue<WindowCounter>(key, out var counter) && counter is not null && counter.ExpiresAt > now)
            {
                return counter.Count >= limit;
            }
        }
        return false;
    }

    private int GetRemainingWindowMinutes(string key)
    {
        var now = DateTimeOffset.UtcNow;
        lock (CounterSync)
        {
            if (_cache.TryGetValue<WindowCounter>(key, out var counter) && counter is not null && counter.ExpiresAt > now)
            {
                var remaining = counter.ExpiresAt - now;
                return remaining.TotalMinutes > 0 ? (int)Math.Ceiling(remaining.TotalMinutes) : 0;
            }
        }
        return 0;
    }

    private void IncrementFixedWindow(string key)
    {
        lock (CounterSync)
        {
            IncrementFixedWindowUnsafe(key);
        }
    }

    private void IncrementFixedWindowUnsafe(string key)
    {
        var now = DateTimeOffset.UtcNow;
        if (_cache.TryGetValue<WindowCounter>(key, out var existing) && existing is not null && existing.ExpiresAt > now)
        {
            var remaining = existing.ExpiresAt - now;
            _cache.Set(key, new WindowCounter(existing.Count + 1, existing.ExpiresAt), remaining);
            return;
        }

        var window = TimeSpan.FromMinutes(_otpSettings.GetEffectiveRateLimitWindowMinutes());
        _cache.Set(key, new WindowCounter(1, now.Add(window)), window);
    }
}
