using System.ComponentModel.DataAnnotations;

namespace ThreeKnightStorage.Contracts.Auth;

public sealed class ForgotPasswordRequest
{
    [Required(ErrorMessage = "Email is required.")]
    [EmailAddress(ErrorMessage = "Invalid email format.")]
    public string Email { get; set; } = string.Empty;
}

public sealed record ForgotPasswordResponse(
    int CooldownSeconds,
    int ExpirationMinutes,
    int MaxRequestsPerHour,
    int RateLimitWindowMinutes);
