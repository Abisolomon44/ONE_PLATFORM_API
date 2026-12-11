using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ONEERP.ERP.API.DTOs;
using ONEERP.ERP.API.Security;
using ONEERP.ERP.API.Services;
using ONEERP.Shared.Constants;
using ONEERP.Shared.Models;

namespace ONEERP.ERP.API.Controllers;

/// <summary>
/// The authenticated user's own notification inbox.
///
/// There is deliberately no endpoint that creates a notification: rows are
/// written by trusted workflows through <see cref="INotificationPublisher"/>.
/// Every query is scoped to the caller's UserId on the server, so holding
/// notifications.view never exposes another user's inbox.
/// </summary>
[Authorize]
[Route("api/notifications")]
public class NotificationsController : BaseController
{
    private readonly INotificationService _service;

    public NotificationsController(INotificationService service)
    {
        _service = service;
    }

    /// <summary>Paginated, filterable inbox for the current user.</summary>
    [HttpGet]
    [Permission(Permissions.NotificationsView)]
    [ProducesResponseType(typeof(ApiResponse<PaginatedResult<NotificationListItemDto>>), 200)]
    public async Task<IActionResult> List(
        [FromQuery] NotificationQueryRequest request, CancellationToken cancellationToken)
    {
        var result = await _service.ListAsync(request, cancellationToken);
        return Ok(ApiResponse<PaginatedResult<NotificationListItemDto>>.Ok(result));
    }

    /// <summary>Drives the header badge. Always over the whole inbox.</summary>
    [HttpGet("unread-count")]
    [Permission(Permissions.NotificationsView)]
    [ProducesResponseType(typeof(ApiResponse<UnreadCountDto>), 200)]
    public async Task<IActionResult> UnreadCount(CancellationToken cancellationToken)
    {
        var count = await _service.GetUnreadCountAsync(cancellationToken);
        return Ok(ApiResponse<UnreadCountDto>.Ok(new UnreadCountDto { UnreadCount = count }));
    }

    /// <summary>Inbox totals, used by the Notification Center header.</summary>
    [HttpGet("summary")]
    [Permission(Permissions.NotificationsView)]
    [ProducesResponseType(typeof(ApiResponse<NotificationSummaryDto>), 200)]
    public async Task<IActionResult> Summary(CancellationToken cancellationToken)
    {
        var summary = await _service.GetSummaryAsync(cancellationToken);
        return Ok(ApiResponse<NotificationSummaryDto>.Ok(summary));
    }

    /// <summary>Type catalogue so the UI never hardcodes the stored codes.</summary>
    [HttpGet("types")]
    [Permission(Permissions.NotificationsView)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<NotificationTypeDto>>), 200)]
    public IActionResult Types()
        => Ok(ApiResponse<IReadOnlyList<NotificationTypeDto>>.Ok(_service.GetTypes()));

    [HttpGet("{id:long}")]
    [Permission(Permissions.NotificationsView)]
    [ProducesResponseType(typeof(ApiResponse<NotificationDetailDto>), 200)]
    [ProducesResponseType(typeof(ApiResponse), 404)]
    public async Task<IActionResult> Get(long id, CancellationToken cancellationToken)
    {
        var result = await _service.GetAsync(id, cancellationToken);
        return Ok(ApiResponse<NotificationDetailDto>.Ok(result));
    }

    [HttpPut("{id:long}/read")]
    [Permission(Permissions.NotificationsManage)]
    public async Task<IActionResult> MarkRead(long id, CancellationToken cancellationToken)
    {
        await _service.MarkReadAsync(id, cancellationToken);
        return Ok(ApiResponse.Ok("Notification marked as read."));
    }

    [HttpPut("read-all")]
    [Permission(Permissions.NotificationsManage)]
    [ProducesResponseType(typeof(ApiResponse<int>), 200)]
    public async Task<IActionResult> MarkAllRead(CancellationToken cancellationToken)
    {
        var updated = await _service.MarkAllReadAsync(cancellationToken);
        return Ok(ApiResponse<int>.Ok(updated, "Notifications marked as read."));
    }

    [HttpPut("{id:long}/archive")]
    [Permission(Permissions.NotificationsManage)]
    public async Task<IActionResult> Archive(long id, CancellationToken cancellationToken)
    {
        await _service.ArchiveAsync(id, cancellationToken);
        return Ok(ApiResponse.Ok("Notification archived."));
    }
}

/// <summary>Per-user delivery preferences for the current user only.</summary>
[Authorize]
[Route("api/notification-preferences")]
public class NotificationPreferencesController : BaseController
{
    private readonly INotificationService _service;

    public NotificationPreferencesController(INotificationService service)
    {
        _service = service;
    }

    [HttpGet]
    [Permission(Permissions.NotificationPreferencesView)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<NotificationPreferenceDto>>), 200)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var result = await _service.GetPreferencesAsync(cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<NotificationPreferenceDto>>.Ok(result));
    }

    /// <summary>Which channels this deployment can deliver on.</summary>
    [HttpGet("channels")]
    [Permission(Permissions.NotificationPreferencesView)]
    [ProducesResponseType(typeof(ApiResponse<NotificationChannelsDto>), 200)]
    public IActionResult Channels()
        => Ok(ApiResponse<NotificationChannelsDto>.Ok(_service.GetChannels()));

    [HttpPut]
    [Permission(Permissions.NotificationPreferencesManage)]
    public async Task<IActionResult> Update(
        [FromBody] UpdateNotificationPreferencesRequest request, CancellationToken cancellationToken)
    {
        await _service.UpdatePreferencesAsync(request, cancellationToken);
        return Ok(ApiResponse.Ok("Notification preferences saved."));
    }
}
