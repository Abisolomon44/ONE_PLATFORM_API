namespace ONEERP.ERP.API.DTOs;

/// <summary>
/// Raw query-string binding for GET /api/notifications. Every value is treated
/// as untrusted and normalised by the service before it reaches SQL.
/// </summary>
public class NotificationQueryRequest
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
    public string? SortBy { get; set; }
    public string? SortDirection { get; set; }

    /// <summary>When true only unread notifications are returned.</summary>
    public bool UnreadOnly { get; set; }

    /// <summary>Archived rows are excluded unless this is set.</summary>
    public bool IncludeArchived { get; set; }

    public string? NotificationType { get; set; }
    public string? Severity { get; set; }
    public string? SourceModule { get; set; }
    public string? Search { get; set; }
    public DateTime? FromUtc { get; set; }
    public DateTime? ToUtc { get; set; }
}

/// <summary>Inbox row. Never contains another user's state.</summary>
public class NotificationListItemDto
{
    public long Id { get; set; }
    public string NotificationType { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string Severity { get; set; } = string.Empty;
    public string SourceModule { get; set; } = string.Empty;
    public string? EntityType { get; set; }
    public string? EntityId { get; set; }
    public long? BranchId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? ExpiresAtUtc { get; set; }
    public bool IsRead { get; set; }
    public DateTime? ReadAtUtc { get; set; }
    public bool IsArchived { get; set; }
}

/// <summary>Detail shape. Identical to the list row today; kept separate so the
/// list contract can stay small if the detail later grows.</summary>
public class NotificationDetailDto : NotificationListItemDto
{
}

public class NotificationSummaryDto
{
    public int TotalCount { get; set; }
    public int UnreadCount { get; set; }
}

public class UnreadCountDto
{
    public int UnreadCount { get; set; }
}

/// <summary>Normalised, validated filter passed from the service to the repository.</summary>
public class NotificationFilter
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
    public bool UnreadOnly { get; set; }
    public bool IncludeArchived { get; set; }
    public string? NotificationType { get; set; }
    public string? Severity { get; set; }
    public string? SourceModule { get; set; }
    public string? Search { get; set; }
    public DateTime? FromUtc { get; set; }
    public DateTime? ToUtc { get; set; }
}

/// <summary>
/// Effective inbox scope. Always derived from the authenticated principal —
/// a caller can never widen UserId or CompanyId through the query string.
/// </summary>
public class NotificationScope
{
    public int UserId { get; set; }
    public long CompanyId { get; set; }
}

/// <summary>One preference row. Delivery flags are only exposed for channels
/// that are actually configured; see NotificationChannels.</summary>
public class NotificationPreferenceDto
{
    public string NotificationType { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string SourceModule { get; set; } = string.Empty;
    public bool InAppEnabled { get; set; } = true;
    public bool EmailEnabled { get; set; }
    public bool SmsEnabled { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
}

public class UpdateNotificationPreferencesRequest
{
    public List<NotificationPreferenceInput> Preferences { get; set; } = new();
}

public class NotificationPreferenceInput
{
    public string NotificationType { get; set; } = string.Empty;
    public bool InAppEnabled { get; set; } = true;
    public bool EmailEnabled { get; set; }
    public bool SmsEnabled { get; set; }
}

/// <summary>Catalogue entry so the UI never hardcodes the type list.</summary>
public class NotificationTypeDto
{
    public string NotificationType { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string SourceModule { get; set; } = string.Empty;
    public string DefaultSeverity { get; set; } = string.Empty;
}

/// <summary>
/// Which delivery channels this deployment can actually deliver on. The UI
/// uses this to disable (not merely hide) unconfigured channels instead of
/// implying that email or SMS would be sent.
/// </summary>
public class NotificationChannelsDto
{
    public bool InApp { get; set; }
    public bool Email { get; set; }
    public bool Sms { get; set; }
}
