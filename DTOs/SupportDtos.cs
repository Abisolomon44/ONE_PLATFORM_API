namespace ONEERP.Platform.API.DTOs;

public sealed class CreateSupportTicketRequest
{
    public int TenantId { get; set; }
    public string? RequesterName { get; set; }
    public string? RequesterEmail { get; set; }
    public string Subject { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string? Category { get; set; }
    public string Priority { get; set; } = "Medium";
}

public sealed class SupportMessageRequest { public string Message { get; set; } = string.Empty; public bool Internal { get; set; } }
public sealed class SupportStatusRequest { public string Status { get; set; } = string.Empty; public string? Reason { get; set; } public string? ResolutionSummary { get; set; } }
public sealed class SupportTicketDto
{
    public long TicketId { get; set; } public string TicketNumber { get; set; } = string.Empty; public int TenantId { get; set; } public string? TenantName { get; set; }
    public string? RequesterName { get; set; } public string? RequesterEmail { get; set; } public string Subject { get; set; } = string.Empty; public string Description { get; set; } = string.Empty;
    public string? Category { get; set; } public string Priority { get; set; } = string.Empty; public string Status { get; set; } = string.Empty; public string? AssignedTeam { get; set; } public string? AssignedAgent { get; set; }
    public string? ResolutionSummary { get; set; } public DateTime? FirstResponseDueAtUtc { get; set; } public DateTime? ResolutionDueAtUtc { get; set; } public DateTime CreatedAtUtc { get; set; } public DateTime? UpdatedAtUtc { get; set; }
}
public sealed class SupportMessageDto { public long MessageId { get; set; } public long TicketId { get; set; } public string SenderType { get; set; } = string.Empty; public string SenderName { get; set; } = string.Empty; public string Message { get; set; } = string.Empty; public bool IsInternal { get; set; } public DateTime CreatedAtUtc { get; set; } }
public sealed class SupportHistoryDto { public long HistoryId { get; set; } public string Action { get; set; } = string.Empty; public string? PreviousValue { get; set; } public string? NewValue { get; set; } public string? Reason { get; set; } public string PerformedBy { get; set; } = string.Empty; public DateTime PerformedAtUtc { get; set; } }
