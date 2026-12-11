namespace ONEERP.ERP.API.DTOs;

/// <summary>
/// Raw query-string binding for GET /api/audit-logs. Every value is treated as
/// untrusted: the query service validates ranges, whitelists the sort key and
/// bounds the string filters before anything reaches SQL.
/// </summary>
public class AuditLogQueryRequest
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
    public string? SortBy { get; set; }
    public string? SortDirection { get; set; }

    public DateTime? FromUtc { get; set; }
    public DateTime? ToUtc { get; set; }
    public string? Search { get; set; }

    public int? ActorUserId { get; set; }
    public string? ModuleCode { get; set; }
    public string? ActionCode { get; set; }
    public string? EntityType { get; set; }
    public string? EntityId { get; set; }
    public string? Outcome { get; set; }

    public int? CompanyId { get; set; }
    public int? BranchId { get; set; }
    public string? Source { get; set; }
    public string? RequestId { get; set; }
}

/// <summary>Row shape returned by the list endpoint. Never contains payloads.</summary>
public class AuditLogListItemDto
{
    public long Id { get; set; }
    public DateTime OccurredAtUtc { get; set; }
    public int? ActorUserId { get; set; }
    public string? ActorDisplayName { get; set; }
    public string? EventType { get; set; }
    public string? ModuleCode { get; set; }
    public string ActionCode { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string? EntityId { get; set; }
    public string Outcome { get; set; } = string.Empty;
    public int? CompanyId { get; set; }
    public int? BranchId { get; set; }
    public string? RequestId { get; set; }
    public string? CorrelationId { get; set; }
    public string Source { get; set; } = string.Empty;
}

/// <summary>One readable before/after pair.</summary>
public class AuditLogChangeDto
{
    public string Property { get; set; } = string.Empty;
    public string? PreviousValue { get; set; }
    public string? NewValue { get; set; }
    /// <summary>Added | Modified | Removed</summary>
    public string ChangeType { get; set; } = string.Empty;
}

/// <summary>Detail shape. Sensitive keys are removed before serialization.</summary>
public class AuditLogDetailDto
{
    public long Id { get; set; }
    public int? TenantId { get; set; }
    public int? CompanyId { get; set; }
    public int? BranchId { get; set; }
    public int? ActorUserId { get; set; }
    public string? ActorDisplayName { get; set; }
    public DateTime OccurredAtUtc { get; set; }
    public string? EventType { get; set; }
    public string? ModuleCode { get; set; }
    public string ActionCode { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string? EntityId { get; set; }
    public string Outcome { get; set; } = string.Empty;
    public string? Reason { get; set; }
    public string? BeforeData { get; set; }
    public string? AfterData { get; set; }
    public string? RequestId { get; set; }
    public string? CorrelationId { get; set; }
    public string Source { get; set; } = string.Empty;
    public string? ErrorCode { get; set; }
    public string? IpAddress { get; set; }
    public string? Metadata { get; set; }

    /// <summary>
    /// Derived from BeforeData/AfterData. Empty when the event captured no
    /// values — the UI must show "not captured" rather than inventing rows.
    /// </summary>
    public List<AuditLogChangeDto> Changes { get; set; } = new();
}

/// <summary>Actor option for the list filter.</summary>
public class AuditActorDto
{
    public int Id { get; set; }
    public string? Name { get; set; }
    public int EventCount { get; set; }
}

public class AuditLogSummaryDto
{
    public int TotalEvents { get; set; }
    public int SuccessfulEvents { get; set; }
    public int FailedEvents { get; set; }
    public int SecurityEvents { get; set; }
    public int DataChangeEvents { get; set; }
}

/// <summary>Normalised, validated filter passed from the service to the repository.</summary>
public class AuditLogFilter
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
    public string SortColumn { get; set; } = "occurredAtUtc";
    public bool SortDescending { get; set; } = true;

    public DateTime? FromUtc { get; set; }
    public DateTime? ToUtc { get; set; }
    public string? Search { get; set; }
    public int? ActorUserId { get; set; }
    public string? ModuleCode { get; set; }
    public string? ActionCode { get; set; }
    public string? EntityType { get; set; }
    public string? EntityId { get; set; }
    public string? Outcome { get; set; }
    public int? CompanyId { get; set; }
    public int? BranchId { get; set; }
    public string? Source { get; set; }
    public string? RequestId { get; set; }
}

/// <summary>
/// Effective read scope for the caller. A null collection means unrestricted
/// (super admin). An empty collection means nothing is visible.
/// </summary>
public class AuditScope
{
    public int TenantId { get; set; }
    public IReadOnlyCollection<int>? AllowedCompanyIds { get; set; }
    public IReadOnlyCollection<int>? AllowedBranchIds { get; set; }
    public bool CanViewSecurityEvents { get; set; }

    public bool IsEmpty =>
        (AllowedCompanyIds is not null && AllowedCompanyIds.Count == 0) ||
        (AllowedBranchIds is not null && AllowedBranchIds.Count == 0);
}
