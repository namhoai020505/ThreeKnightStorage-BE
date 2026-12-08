using SelfStorageSystem.Domain.Common;

namespace SelfStorageSystem.Domain.Errors;

public static class AiSupportErrors
{
    public static readonly Error Disabled =
        Error.ServiceUnavailable(
            "AiSupport.Disabled",
            "Trợ lý AI hướng dẫn hiện đang tạm tắt. Vui lòng xem thông tin trực tiếp trên website hoặc gửi ticket hỗ trợ để nhân viên giúp bạn.");

    public static readonly Error ProviderNotConfigured =
        Error.ServiceUnavailable(
            "AiSupport.ProviderNotConfigured",
            "Trợ lý AI hiện chưa sẵn sàng cấu hình trên máy chủ. Vui lòng gửi ticket hỗ trợ hoặc liên hệ nhân viên cơ sở để được hỗ trợ.");

    public static readonly Error ProviderUnavailable =
        Error.ServiceUnavailable(
            "AiSupport.ProviderUnavailable",
            "Trợ lý AI hiện đang tạm gián đoạn. Vui lòng thử lại sau ít phút hoặc gửi ticket hỗ trợ để nhân viên giúp bạn.");

    public static readonly Error ProviderTimeout =
        Error.ServiceUnavailable(
            "AiSupport.ProviderTimeout",
            "Trợ lý AI phản hồi quá thời gian cho phép. Vui lòng thử lại sau hoặc gửi ticket hỗ trợ để nhân viên giúp bạn.");

    public static Error RateLimitExceeded(int retryAfterSeconds) =>
        Error.TooManyRequests(
            "AiSupport.RateLimitExceeded",
            $"Bạn đã gửi quá nhiều câu hỏi cho trợ lý AI trong thời gian ngắn. Vui lòng thử lại sau {Math.Max(1, retryAfterSeconds)} giây.");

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
