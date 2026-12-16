using System.ComponentModel.DataAnnotations;

namespace ThreeKnightStorage.Contracts.Auth;

public class VerifyOtpRequest
{
    [Required(ErrorMessage = "Email is required.")]
    [EmailAddress(ErrorMessage = "Invalid email format.")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "OTP code is required.")]
    public string OtpCode { get; set; } = string.Empty;

    public bool RememberMe { get; set; } = true;
}
