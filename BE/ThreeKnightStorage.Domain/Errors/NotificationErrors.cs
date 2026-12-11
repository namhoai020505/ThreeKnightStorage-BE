using ThreeKnightStorage.Domain.Common;

namespace ThreeKnightStorage.Domain.Errors;

public static class NotificationErrors
{
    public static readonly Error NotificationNotFound =
        Error.NotFound("Notification.NotFound", "Không tìm thấy thông báo hoặc bạn không có quyền truy cập.");

    public static readonly Error InvalidQuery =
        Error.Validation("Notification.InvalidQuery", "Tham số truy vấn thông báo không hợp lệ.");
}
