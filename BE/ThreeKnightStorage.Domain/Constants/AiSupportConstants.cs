namespace ThreeKnightStorage.Domain.Constants;

public static class AiSupportConstants
{
    public const string V1RoutePrefix = "api/v1/ai-support";
    public const string CustomerRoutePrefix = "api/customer/ai-support";

    public const string DefaultAssistantNameVi = "Kỵ sĩ hỗ trợ Three Knight Storage";
    public const string DefaultAssistantNameEn = "Three Knight Storage Support Knight";

    public const string DefaultGeminiBaseUrl = "https://generativelanguage.googleapis.com/v1beta";
    public const string DefaultGeminiModel = "gemini-3.5-flash-lite";
    public static readonly string[] DefaultGeminiFallbackModels =
    {
        "gemini-flash-lite-latest",
        "gemini-3.6-flash",
        "gemini-flash-latest"
    };
    public const string GeminiApiKeyHeader = "x-goog-api-key";
    public const string GeminiApiKeyEnvVar = "GEMINI_API_KEY";
    public const string GeminiGcpProjectIdPrefix = "gen-lang-client-";

    public const int DefaultTimeoutSeconds = 40;
    public const int PerAttemptFallbackTimeoutSeconds = 18;
    public const int MinTimeoutSeconds = 5;
    public const int MaxTimeoutSeconds = 60;
    public const double DefaultTemperature = 0.2;
    public const int DefaultMaxOutputTokens = 2048;
    public const int MinOutputTokens = 128;
    public const int MaxOutputTokensCap = 4096;

    public const int DefaultMaxMessageLength = 1000;
    public const int DefaultMaxHistoryTurns = 6;
    public const int DefaultMaxHistoryMessageLength = 1000;
    public const int DefaultMaxRequestsPerMinute = 10;
    public const int DefaultMaxRequestsPerHour = 60;
    public const int DefaultRateLimitWindowMinutes = 60;
    public const int DefaultGuestDailyLimit = 9;
    public const int DefaultAuthenticatedDailyLimit = 50;
    public const string DefaultDailyQuotaTimezone = TimezoneConstants.DefaultVietnam;
    public const int PerMinuteWindowMinutes = 1;
    public const int MaxFacilitiesInContext = 20;
    public const int MaxErrorMessageLogLength = 200;
    public static readonly int[] RetryableFallbackStatusCodes = [404, 429, 503, 504];

    public const string OutOfScopeMarker = "[OUT_OF_SCOPE]";
    public const string SuggestTicketMarker = "[SUGGEST_TICKET]";

    public static class Languages
    {
        public const string Vietnamese = "vi";
        public const string English = "en";

        public static readonly string[] Supported = { Vietnamese, English };
    }

    public static class ConversationRoles
    {
        public const string User = "user";
        public const string Assistant = "assistant";
        public const string GeminiModel = "model";

        public static readonly string[] AllowedClientRoles = { User, Assistant };
    }

    public static class SuggestedActions
    {
        public const string OpenSupportTicket = "open_support_ticket";
        public const string OpenUrgentCheckInTicket = "open_urgent_check_in_ticket";
        public const string OpenCompensationClaim = "open_compensation_claim";
        public const string BrowseFacilities = "browse_facilities";
        public const string SignIn = "sign_in";
    }

    public static class ClientIdentifierPrefixes
    {
        public const string User = "user:";
        public const string Ip = "ip:";
        public const string AnonymousFallback = "ip:unknown";
    }

    public static class GroundingSources
    {
        public const string LiveFacilitiesAndRates = "live_facilities_and_rates";
        public const string LiveUnitTypes = "live_unit_types";
        public const string LiveFeeRules = "live_fee_rules";
        public const string LiveTransferLimitsPolicy = "live_transfer_limits_policy";
        public const string LiveSystemSettings = "live_system_settings";
        public const string OfficialSwpWorkflows = "official_swp_workflows";
    }

    public static class CacheKeyPrefixes
    {
        public const string MinuteLimit = "AI_SUPPORT_MIN";
        public const string HourLimit = "AI_SUPPORT_HOUR";
        public const string DailyQuota = "AI_SUPPORT_DAY";
    }

    public static readonly string[] PlaceholderKeyPrefixes =
    {
        "__SET_",
        "CHANGE_ME",
        "YOUR_GEMINI",
        "YOUR_API_KEY",
        "REPLACE_"
    };
}
