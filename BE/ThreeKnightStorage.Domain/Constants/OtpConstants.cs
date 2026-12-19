namespace ThreeKnightStorage.Domain.Constants;

public static class OtpConstants
{
    public const int DefaultExpirationMinutes = 10;
    public const int DefaultCodeLength = 6;
    public const int MinCodeLength = 4;
    public const int MaxCodeLength = 9;
    public const int DefaultResendCooldownSeconds = 60;
    public const int DefaultMaxFailedAttempts = 5;
    public const int DefaultMaxRequestsPerHour = 5;
    public const int DefaultRateLimitWindowMinutes = 60;
    public const int DefaultLockoutMinutes = 15;
    public const int DefaultMaxRequestsPerIpPerHour = 20;

    public static class Purposes
    {
        public const string Register = "register";
        public const string ForgotPassword = "forgot_password";
        public const string PinSecurity = "pin_security";
    }

    public static class CacheKeyPrefixes
    {
        public const string Otp = "OTP";
        public const string Cooldown = "OTP_COOLDOWN";
        public const string Hourly = "OTP_HOURLY";
        public const string IpHourly = "OTP_IP_HOURLY";
        public const string Failed = "OTP_FAILED";
        public const string Lockout = "OTP_LOCKOUT";
    }
}
