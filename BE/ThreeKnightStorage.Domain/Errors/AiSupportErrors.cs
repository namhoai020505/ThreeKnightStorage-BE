using ThreeKnightStorage.Domain.Common;

namespace ThreeKnightStorage.Domain.Errors;

public static class AiSupportErrors
{
    public static readonly Error Disabled =
        Error.ServiceUnavailable(
            "AiSupport.Disabled",
            "Kỵ sĩ hỗ trợ hiện đang tạm nghỉ. Bạn có thể xem thông tin trực tiếp trên website hoặc gửi ticket hỗ trợ để nhân viên giúp bạn nhé.");

    public static readonly Error ProviderNotConfigured =
        Error.ServiceUnavailable(
            "AiSupport.ProviderNotConfigured",
            "Kỵ sĩ hỗ trợ hiện chưa sẵn sàng cấu hình trên máy chủ. Bạn vui lòng gửi ticket hỗ trợ hoặc liên hệ nhân viên cơ sở để được hỗ trợ nhé.");

    public static readonly Error ProviderUnavailable =
        Error.ServiceUnavailable(
            "AiSupport.ProviderUnavailable",
            "Kỵ sĩ hỗ trợ hiện đang tạm bận một chút. Bạn vui lòng thử lại sau ít phút hoặc gửi ticket hỗ trợ để nhân viên giúp bạn nhé.");

    public static readonly Error ProviderTimeout =
        Error.ServiceUnavailable(
            "AiSupport.ProviderTimeout",
            "Kỵ sĩ hỗ trợ đang phản hồi hơi chậm hơn bình thường. Bạn thử gửi lại câu hỏi hoặc mở ticket hỗ trợ để nhân viên giúp bạn ngay nhé.");

    public static Error RateLimitExceeded(int retryAfterSeconds, string? assistantName = null)
    {
        var name = string.IsNullOrWhiteSpace(assistantName) ? "Trợ lý AI" : assistantName.Trim();
        return Error.TooManyRequests(
            "AiSupport.RateLimitExceeded",
            $"Bạn vừa gửi khá nhiều câu hỏi trong thời gian ngắn. Cho {name} nghỉ lấy hơi một chút rồi thử lại sau {Math.Max(1, retryAfterSeconds)} giây nhé!");
    }

    public static Error DailyLimitExceeded(int dailyLimit, string language = "vi", string? assistantName = null)
    {
        var isEn = string.Equals(language, "en", StringComparison.OrdinalIgnoreCase);
        var name = string.IsNullOrWhiteSpace(assistantName)
            ? (isEn ? "our AI Assistant" : "Trợ lý AI")
            : assistantName.Trim();
        return Error.TooManyRequests(
            "AiSupport.DailyLimitExceeded",
            isEn
                ? $"You've reached today's limit of {dailyLimit} questions with {name}. Your daily quota resets at midnight (00:00), or you can submit a Support Ticket for direct staff help."
                : $"Bạn đã dùng hết {dailyLimit} lượt hỏi {name} trong hôm nay rồi nha! Lượt hỏi sẽ được làm mới vào 00:00 ngày mai, hoặc bạn có thể gửi Support Ticket để nhân viên hỗ trợ trực tiếp nhé.");
    }

    public static Error DisabledFor(string? assistantName)
    {
        var name = string.IsNullOrWhiteSpace(assistantName) ? "Trợ lý AI" : assistantName.Trim();
        return Error.ServiceUnavailable(
            Disabled.Code,
            $"{name} hiện đang tạm nghỉ. Bạn có thể xem thông tin trực tiếp trên website hoặc gửi ticket hỗ trợ để nhân viên giúp bạn nhé.");
    }

    public static Error ProviderNotConfiguredFor(string? assistantName)
    {
        var name = string.IsNullOrWhiteSpace(assistantName) ? "Trợ lý AI" : assistantName.Trim();
        return Error.ServiceUnavailable(
            ProviderNotConfigured.Code,
            $"{name} hiện chưa sẵn sàng cấu hình trên máy chủ. Bạn vui lòng gửi ticket hỗ trợ hoặc liên hệ nhân viên cơ sở để được hỗ trợ nhé.");
    }

    public static readonly Error EmptyMessage =
        Error.Validation(
            "AiSupport.EmptyMessage",
            "Vui lòng nhập nội dung câu hỏi.");

    public static Error MessageTooLong(int maxLength) =>
        Error.Validation(
            "AiSupport.MessageTooLong",
            $"Nội dung câu hỏi không được vượt quá {maxLength} ký tự.");

    public static Error HistoryTooLong(int maxTurns) =>
        Error.Validation(
            "AiSupport.HistoryTooLong",
            $"Lịch sử hội thoại gửi kèm không được vượt quá {maxTurns} tin nhắn gần nhất.");

    public static readonly Error InvalidHistoryItem =
        Error.Validation(
            "AiSupport.InvalidHistoryItem",
            "Lịch sử hội thoại chứa vai trò hoặc nội dung không hợp lệ.");
}
