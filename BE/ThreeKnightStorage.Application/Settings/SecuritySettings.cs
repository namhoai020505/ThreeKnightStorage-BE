using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Application.Settings;

public sealed class SecuritySettings
{
    public const string SectionName = "SecuritySettings";

    public string PinProtectionKey { get; set; } = string.Empty;
    public string[] LegacyPinProtectionKeys { get; set; } = [];
    public string QrSigningKey { get; set; } = string.Empty;
    public int MinSigningKeyLength { get; set; } = SecurityConstants.MinSigningKeyLength;
    public string DefaultFallbackIpAddress { get; set; } = SecurityConstants.DefaultFallbackIpAddress;
}
