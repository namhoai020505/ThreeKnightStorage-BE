using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Application.Interfaces;

public interface IOtpService
{
    string GenerateAndStoreOtp(string email, string purpose = OtpConstants.Purposes.Register);
    void RecordRequestThrottle(string email, string purpose = OtpConstants.Purposes.Register);
    bool VerifyOtp(string email, string otpCode, string purpose = OtpConstants.Purposes.Register);
    void InvalidateOtp(string email, string purpose = OtpConstants.Purposes.Register);

    // Anti-spam helpers (email-level cooldown & fixed-window quota shared across OTP purposes)
    bool IsInCooldown(string email, string purpose = OtpConstants.Purposes.Register);
    int GetRemainingCooldownSeconds(string email, string purpose = OtpConstants.Purposes.Register);
    bool HasExceededHourlyLimit(string email, string purpose = OtpConstants.Purposes.Register);
    int GetRemainingHourlyWindowMinutes(string email, string purpose = OtpConstants.Purposes.Register);

    // IP-level anti-spam helpers
    bool HasExceededIpHourlyLimit(string? ipAddress);
    int GetRemainingIpHourlyWindowMinutes(string? ipAddress);
    void RecordIpRequest(string? ipAddress);

    // Verification brute-force helpers (isolated per OTP purpose)
    bool IsLockedOut(string email, string purpose = OtpConstants.Purposes.Register);
    int GetRemainingLockoutMinutes(string email, string purpose = OtpConstants.Purposes.Register);
    int RecordFailedAttempt(string email, string purpose = OtpConstants.Purposes.Register);
    bool HasExceededMaxAttempts(string email, string purpose = OtpConstants.Purposes.Register);
    int GetRemainingAttempts(string email, string purpose = OtpConstants.Purposes.Register);
}
