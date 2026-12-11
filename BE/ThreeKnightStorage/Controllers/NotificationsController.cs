using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Contracts.Common;
using ThreeKnightStorage.Contracts.Notifications;
using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Controllers;

[ApiController]
[Authorize]
public sealed class NotificationsController(INotificationService notificationService) : ControllerBase
{
    [HttpGet(NotificationRoutes.Base)]
    [HttpGet(NotificationRoutes.V1Base)]
    [ProducesResponseType(typeof(ApiResponse<NotificationInboxPageDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetMyNotifications(
        [FromQuery] NotificationQueryParameters query,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await notificationService.GetMyNotificationsAsync(userId, query, cancellationToken);
        return Ok(ApiResponse<NotificationInboxPageDto>.Ok(result, "Retrieved notifications successfully."));
    }

    [HttpGet($"{NotificationRoutes.Base}/{NotificationRoutes.UnreadCount}")]
    [HttpGet($"{NotificationRoutes.V1Base}/{NotificationRoutes.UnreadCount}")]
    [ProducesResponseType(typeof(ApiResponse<UnreadCountDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetUnreadCount(CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await notificationService.GetUnreadCountAsync(userId, cancellationToken);
        return Ok(ApiResponse<UnreadCountDto>.Ok(result, "Retrieved unread notification count successfully."));
    }

    [HttpPatch($"{NotificationRoutes.Base}/{NotificationRoutes.MarkRead}")]
    [HttpPatch($"{NotificationRoutes.V1Base}/{NotificationRoutes.MarkRead}")]
    [ProducesResponseType(typeof(ApiResponse<NotificationItemDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> MarkAsRead(
        [FromRoute] long id,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await notificationService.MarkAsReadAsync(userId, id, cancellationToken);
        return Ok(ApiResponse<NotificationItemDto>.Ok(result, "Notification marked as read."));
    }

    [HttpPatch($"{NotificationRoutes.Base}/{NotificationRoutes.MarkAllRead}")]
    [HttpPatch($"{NotificationRoutes.V1Base}/{NotificationRoutes.MarkAllRead}")]
    [ProducesResponseType(typeof(ApiResponse<MarkAllNotificationsReadResultDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> MarkAllAsRead(CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await notificationService.MarkAllAsReadAsync(userId, cancellationToken);
        return Ok(ApiResponse<MarkAllNotificationsReadResultDto>.Ok(result, "All unread notifications marked as read."));
    }

    private bool TryGetUserId(out long userId)
    {
        userId = 0;
        var claim = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        return !string.IsNullOrEmpty(claim) && long.TryParse(claim, out userId);
    }
}
