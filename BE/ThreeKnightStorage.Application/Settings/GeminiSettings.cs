using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Application.Settings;

public sealed class GeminiSettings
{
    public const string SectionName = "GeminiSettings";

    public string ApiKey { get; set; } = string.Empty;
    public string BaseUrl { get; set; } = AiSupportConstants.DefaultGeminiBaseUrl;
    public string Model { get; set; } = AiSupportConstants.DefaultGeminiModel;
    public string[] FallbackModels { get; set; } = AiSupportConstants.DefaultGeminiFallbackModels;
    public int TimeoutSeconds { get; set; } = AiSupportConstants.DefaultTimeoutSeconds;
    public double Temperature { get; set; } = AiSupportConstants.DefaultTemperature;
    public int MaxOutputTokens { get; set; } = AiSupportConstants.DefaultMaxOutputTokens;

    public bool IsConfigured => IsRealKey(ApiKey);

    public bool LooksLikeGcpProjectId =>
        !string.IsNullOrWhiteSpace(ApiKey) &&
        ApiKey.Trim().StartsWith(AiSupportConstants.GeminiGcpProjectIdPrefix, StringComparison.OrdinalIgnoreCase);

    public string GetEffectiveBaseUrl() =>
        string.IsNullOrWhiteSpace(BaseUrl)
            ? AiSupportConstants.DefaultGeminiBaseUrl
            : BaseUrl.Trim().TrimEnd('/');

    public string GetEffectiveModel() =>
        string.IsNullOrWhiteSpace(Model)
            ? AiSupportConstants.DefaultGeminiModel
            : Model.Trim();

    public IReadOnlyList<string> GetEffectiveModelChain()
    {
        var chain = new List<string> { GetEffectiveModel() };
        if (FallbackModels is { Length: > 0 })
        {
            foreach (var fallback in FallbackModels)
            {
                if (string.IsNullOrWhiteSpace(fallback)) continue;
                var normalized = fallback.Trim();
                if (!chain.Contains(normalized, StringComparer.OrdinalIgnoreCase))
                {
                    chain.Add(normalized);
                }
            }
        }
        return chain;
    }

    public int GetEffectiveTimeoutSeconds() =>
        TimeoutSeconds > 0
            ? Math.Clamp(TimeoutSeconds, AiSupportConstants.MinTimeoutSeconds, AiSupportConstants.MaxTimeoutSeconds)
            : AiSupportConstants.DefaultTimeoutSeconds;

    public double GetEffectiveTemperature() =>
        double.IsFinite(Temperature)
            ? Math.Clamp(Temperature, 0.0, 1.0)
            : AiSupportConstants.DefaultTemperature;

    public int GetEffectiveMaxOutputTokens() =>
        MaxOutputTokens > 0
            ? Math.Clamp(MaxOutputTokens, AiSupportConstants.MinOutputTokens, AiSupportConstants.MaxOutputTokensCap)
            : AiSupportConstants.DefaultMaxOutputTokens;

    private static bool IsRealKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var trimmed = value.Trim();
        foreach (var prefix in AiSupportConstants.PlaceholderKeyPrefixes)
        {
            if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }
}
