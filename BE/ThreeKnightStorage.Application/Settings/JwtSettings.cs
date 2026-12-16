using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Application.Settings;

public class JwtSettings
{
    public const string SectionName = "JwtSettings";

    public string Issuer { get; set; } = string.Empty;
    public string Audience { get; set; } = string.Empty;
    public string Secret { get; set; } = string.Empty;
    public bool EncryptToken { get; set; } = true;
    public string EncryptionKey { get; set; } = string.Empty;
    public int AccessTokenMinutes { get; set; } = AuthConstants.DefaultAccessTokenMinutes;
    public int RefreshTokenDays { get; set; } = AuthConstants.DefaultRefreshTokenDays;
    public int RememberMeRefreshTokenDays { get; set; } = AuthConstants.DefaultRememberMeRefreshTokenDays;
}
