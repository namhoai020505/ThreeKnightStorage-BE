namespace ThreeKnightStorage.Application.Settings;

public class CorsSettings
{
    public const string SectionName = "CorsSettings";
    public const string PolicyName = "FrontendCorsPolicy";

    public string[] AllowedOrigins { get; set; } = [];
    public string[] AllowedOriginHostSuffixes { get; set; } = [".vercel.app"];
    public string[] AllowedLocalHosts { get; set; } = ["localhost", "127.0.0.1"];
    public bool AllowLocalhostInConfiguredMode { get; set; } = true;
}
