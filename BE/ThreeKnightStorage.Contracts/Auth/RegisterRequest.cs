using System.ComponentModel.DataAnnotations;
using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Contracts.Auth;

public class RegisterRequest
{
    [Required(ErrorMessage = "Full name is required.")]
    [MaxLength(100, ErrorMessage = "Full name cannot exceed 100 characters.")]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Email is required.")]
    [EmailAddress(ErrorMessage = "Invalid email format.")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Password is required.")]
    [MinLength(6, ErrorMessage = "Password must be at least 6 characters.")]
    public string Password { get; set; } = string.Empty;

    [Required(ErrorMessage = "Phone number is required.")]
    [Phone(ErrorMessage = "Invalid phone number format.")]
    public string PhoneNumber { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập số CCCD (12 chữ số).")]
    [RegularExpression(VietnamCccdConstants.RegexPattern, ErrorMessage = "Số CCCD phải gồm đúng 12 chữ số (0–9).")]
    public string IdentityNumber { get; set; } = string.Empty;
}
