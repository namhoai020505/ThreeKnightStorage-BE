using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Application.Settings;

public class OtpSettings
{
    public const string SectionName = "OtpSettings";

    public int ExpirationMinutes { get; set; } = OtpConstants.DefaultExpirationMinutes;
    public int CodeLength { get; set; } = OtpConstants.DefaultCodeLength;
    public int ResendCooldownSeconds { get; set; } = OtpConstants.DefaultResendCooldownSeconds;
    public int MaxFailedAttempts { get; set; } = OtpConstants.DefaultMaxFailedAttempts;
    public int MaxRequestsPerHour { get; set; } = OtpConstants.DefaultMaxRequestsPerHour;
    public int RateLimitWindowMinutes { get; set; } = OtpConstants.DefaultRateLimitWindowMinutes;
    public int LockoutMinutes { get; set; } = OtpConstants.DefaultLockoutMinutes;
    public int MaxRequestsPerIpPerHour { get; set; } = OtpConstants.DefaultMaxRequestsPerIpPerHour;

    public int GetEffectiveExpirationMinutes() =>
        ExpirationMinutes > 0 ? ExpirationMinutes : OtpConstants.DefaultExpirationMinutes;

    public int GetEffectiveCodeLength() =>
        CodeLength > 0
            ? Math.Clamp(CodeLength, OtpConstants.MinCodeLength, OtpConstants.MaxCodeLength)
            : OtpConstants.DefaultCodeLength;

    public int GetEffectiveResendCooldownSeconds() =>
        ResendCooldownSeconds > 0 ? ResendCooldownSeconds : OtpConstants.DefaultResendCooldownSeconds;

    public int GetEffectiveMaxFailedAttempts() =>
        MaxFailedAttempts > 0 ? MaxFailedAttempts : OtpConstants.DefaultMaxFailedAttempts;

    public int GetEffectiveMaxRequestsPerHour() =>
        MaxRequestsPerHour > 0 ? MaxRequestsPerHour : OtpConstants.DefaultMaxRequestsPerHour;

    public int GetEffectiveRateLimitWindowMinutes() =>
        RateLimitWindowMinutes > 0 ? RateLimitWindowMinutes : OtpConstants.DefaultRateLimitWindowMinutes;

    public int GetEffectiveLockoutMinutes() =>
        LockoutMinutes > 0 ? LockoutMinutes : OtpConstants.DefaultLockoutMinutes;

    public int GetEffectiveMaxRequestsPerIpPerHour() =>
        MaxRequestsPerIpPerHour > 0 ? MaxRequestsPerIpPerHour : OtpConstants.DefaultMaxRequestsPerIpPerHour;
}
