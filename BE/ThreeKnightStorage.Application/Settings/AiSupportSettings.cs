using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Application.Settings;

public sealed class AiSupportSettings
{
    public const string SectionName = "AiSupportSettings";

    public bool Enabled { get; set; } = true;
    public string AssistantName { get; set; } = AiSupportConstants.DefaultAssistantNameVi;
    public string AssistantNameEn { get; set; } = string.Empty;
    public int MaxMessageLength { get; set; } = AiSupportConstants.DefaultMaxMessageLength;
    public int MaxHistoryTurns { get; set; } = AiSupportConstants.DefaultMaxHistoryTurns;
    public int MaxHistoryMessageLength { get; set; } = AiSupportConstants.DefaultMaxHistoryMessageLength;
    public int MaxRequestsPerMinute { get; set; } = AiSupportConstants.DefaultMaxRequestsPerMinute;
    public int MaxRequestsPerHour { get; set; } = AiSupportConstants.DefaultMaxRequestsPerHour;
    public int RateLimitWindowMinutes { get; set; } = AiSupportConstants.DefaultRateLimitWindowMinutes;
    public int GuestDailyLimit { get; set; } = AiSupportConstants.DefaultGuestDailyLimit;
    public int AuthenticatedDailyLimit { get; set; } = AiSupportConstants.DefaultAuthenticatedDailyLimit;
    public string DailyQuotaTimezone { get; set; } = AiSupportConstants.DefaultDailyQuotaTimezone;

    public string GetEffectiveAssistantName(string language)
    {
        if (string.Equals(language, AiSupportConstants.Languages.English, StringComparison.OrdinalIgnoreCase))
        {
            return string.IsNullOrWhiteSpace(AssistantNameEn)
                ? AiSupportConstants.DefaultAssistantNameEn
                : AssistantNameEn.Trim();
        }

        return string.IsNullOrWhiteSpace(AssistantName)
            ? AiSupportConstants.DefaultAssistantNameVi
            : AssistantName.Trim();
    }

    public int GetEffectiveMaxMessageLength() =>
        MaxMessageLength > 0 ? MaxMessageLength : AiSupportConstants.DefaultMaxMessageLength;

    public int GetEffectiveMaxHistoryTurns() =>
        MaxHistoryTurns >= 0 ? MaxHistoryTurns : AiSupportConstants.DefaultMaxHistoryTurns;

    public int GetEffectiveMaxHistoryMessageLength() =>
        MaxHistoryMessageLength > 0 ? MaxHistoryMessageLength : AiSupportConstants.DefaultMaxHistoryMessageLength;

    public int GetEffectiveMaxRequestsPerMinute() =>
        MaxRequestsPerMinute > 0 ? MaxRequestsPerMinute : AiSupportConstants.DefaultMaxRequestsPerMinute;

    public int GetEffectiveMaxRequestsPerHour() =>
        MaxRequestsPerHour > 0 ? MaxRequestsPerHour : AiSupportConstants.DefaultMaxRequestsPerHour;

    public int GetEffectiveRateLimitWindowMinutes() =>
        RateLimitWindowMinutes > 0 ? RateLimitWindowMinutes : AiSupportConstants.DefaultRateLimitWindowMinutes;

    public int GetEffectiveGuestDailyLimit() =>
        GuestDailyLimit > 0 ? GuestDailyLimit : AiSupportConstants.DefaultGuestDailyLimit;

    public int GetEffectiveAuthenticatedDailyLimit() =>
        AuthenticatedDailyLimit > 0 ? AuthenticatedDailyLimit : AiSupportConstants.DefaultAuthenticatedDailyLimit;

    public string GetEffectiveDailyQuotaTimezone() =>
        string.IsNullOrWhiteSpace(DailyQuotaTimezone)
            ? AiSupportConstants.DefaultDailyQuotaTimezone
            : DailyQuotaTimezone.Trim();
}
