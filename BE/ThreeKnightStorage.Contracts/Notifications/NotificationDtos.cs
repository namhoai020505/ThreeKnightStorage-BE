using System.ComponentModel.DataAnnotations;
using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Contracts.Notifications;

public class NotificationQueryParameters
{
    [Range(NotificationDefaults.DefaultPageNumber, int.MaxValue)]
    public int PageNumber { get; set; } = NotificationDefaults.DefaultPageNumber;

    [Range(NotificationDefaults.DefaultPageNumber, NotificationDefaults.MaxPageSize)]
    public int PageSize { get; set; } = NotificationDefaults.DefaultPageSize;

    public bool? UnreadOnly { get; set; }

    [MaxLength(NotificationDefaults.MaxSubjectLength)]
    public string? TemplateCode { get; set; }
}

public class NotificationItemDto
{
    public long Id { get; set; }
    public string Channel { get; set; } = string.Empty;
    public string TemplateCode { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = "{}";
    public object? Data { get; set; }
    public string Status { get; set; } = string.Empty;
    public bool IsRead { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
    public DateTimeOffset ScheduledAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public class NotificationInboxPageDto
{
    public IReadOnlyList<NotificationItemDto> Items { get; set; } = Array.Empty<NotificationItemDto>();
    public int TotalCount { get; set; }
    public int UnreadCount { get; set; }
    public int PageNumber { get; set; }
    public int PageSize { get; set; }
    public int TotalPages { get; set; }
}

public class UnreadCountDto
{
    public int UnreadCount { get; set; }
}

public class MarkAllNotificationsReadResultDto
{
    public int MarkedCount { get; set; }
    public DateTimeOffset ReadAt { get; set; }
}
