using System.ComponentModel.DataAnnotations;

namespace ThreeKnightStorage.Contracts.Auth;

public class GoogleLoginRequest
{
    [Required(ErrorMessage = "Google ID Token is required.")]
    public string IdToken { get; set; } = string.Empty;

    public bool RememberMe { get; set; } = true;
}
