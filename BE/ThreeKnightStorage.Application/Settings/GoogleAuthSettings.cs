namespace ThreeKnightStorage.Application.Settings;

public class GoogleAuthSettings
{
    public const string SectionName = "GoogleAuthSettings";

    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;
    public int IssuedAtClockToleranceMinutes { get; set; } = 10;
    public int ExpirationTimeClockToleranceMinutes { get; set; } = 10;
}
