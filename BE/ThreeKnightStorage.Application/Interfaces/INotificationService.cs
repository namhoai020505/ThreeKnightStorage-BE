using ThreeKnightStorage.Contracts.Notifications;

namespace ThreeKnightStorage.Application.Interfaces;

public sealed record NotificationDispatchRequest(
    string TemplateCode,
    IReadOnlyDictionary<string, string?> Tokens,
    object? Data = null,
    string? DeduplicationKeyPrefix = null,
    string? Channel = null
);

public interface INotificationService
{
    Task<NotificationInboxPageDto> GetMyNotificationsAsync(
        long userId,
        NotificationQueryParameters query,
        CancellationToken cancellationToken = default);

    Task<UnreadCountDto> GetUnreadCountAsync(
        long userId,
        CancellationToken cancellationToken = default);

    Task<NotificationItemDto> MarkAsReadAsync(
        long userId,
        long notificationId,
        CancellationToken cancellationToken = default);

    Task<MarkAllNotificationsReadResultDto> MarkAllAsReadAsync(
        long userId,
        CancellationToken cancellationToken = default);

    Task DispatchToUsersAsync(
        NotificationDispatchRequest request,
        IEnumerable<long> recipientUserIds,
        CancellationToken cancellationToken = default);

    Task DispatchToFacilityRolesAsync(
        NotificationDispatchRequest request,
        long facilityId,
        IEnumerable<string> roleCodes,
        CancellationToken cancellationToken = default);

    Task DispatchToActiveCustomersAsync(
        NotificationDispatchRequest request,
        long? scopeFacilityId = null,
        CancellationToken cancellationToken = default);

    Task DispatchToRolesAsync(
        NotificationDispatchRequest request,
        IEnumerable<string> roleCodes,
        long? scopeFacilityId = null,
        CancellationToken cancellationToken = default);
}
