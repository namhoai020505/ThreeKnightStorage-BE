using System.ComponentModel.DataAnnotations;
using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Contracts.Customer.AiSupport;

public sealed class AiSupportChatRequest
{
    [Required(ErrorMessage = "Vui lòng nhập nội dung câu hỏi.")]
    public string Message { get; set; } = string.Empty;

    public List<AiSupportHistoryItemDto>? History { get; set; }

    public long? FacilityId { get; set; }

    public string? Language { get; set; } = AiSupportConstants.Languages.Vietnamese;
}

public sealed class AiSupportHistoryItemDto
{
    [Required]
    public string Role { get; set; } = string.Empty;

    [Required]
    public string Content { get; set; } = string.Empty;
}

public sealed record AiSupportQuotaDto(
    int DailyLimit,
    int UsedToday,
    int RemainingToday,
    bool IsAuthenticated,
    bool LoginRequired,
    DateTimeOffset ResetsAt);

public sealed record AiSupportLimitsDto(
    int MaxMessageLength,
    int MaxHistoryTurns,
    int MaxHistoryMessageLength,
    int MaxRequestsPerMinute,
    int MaxRequestsPerHour,
    int GuestDailyLimit = AiSupportConstants.DefaultGuestDailyLimit,
    int AuthenticatedDailyLimit = AiSupportConstants.DefaultAuthenticatedDailyLimit);

public sealed record AiSupportSupportChannelDto(
    string SupportTicketEndpoint,
    string UrgentCheckInEndpoint,
    string CompensationClaimEndpoint,
    IReadOnlyList<string> TicketCategories,
    string GuidanceNote);

public sealed record AiSupportGreetingDto(
    string AssistantName,
    string Greeting,
    string ScopeNotice,
    IReadOnlyList<string> SuggestedPrompts,
    AiSupportLimitsDto Limits,
    AiSupportSupportChannelDto SupportChannel,
    bool IsAvailable,
    AiSupportQuotaDto? Quota = null);

public sealed record AiSupportChatResponseDto(
    string Reply,
    bool OutOfScope,
    bool SuggestSupportTicket,
    string? SuggestedAction,
    bool SensitiveInputDetected,
    IReadOnlyList<string> GroundingSources,
    DateTimeOffset GeneratedAt,
    bool LoginRequired = false,
    AiSupportQuotaDto? Quota = null);
