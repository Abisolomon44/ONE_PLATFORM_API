using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ONEERP.ERP.API.DTOs;
using ONEERP.ERP.API.Security;
using ONEERP.ERP.API.Services;
using ONEERP.Shared.Constants;
using ONEERP.Shared.Models;

namespace ONEERP.ERP.API.Controllers;

/// <summary>
/// Read-only audit trail. There is deliberately no create, update or delete
/// endpoint: audit rows are appended by trusted server-side workflows through
/// <see cref="IAuditService"/> and are immutable to API callers.
/// </summary>
[Authorize]
[Route("api/audit-logs")]
public class AuditLogsController : BaseController
{
    private readonly IAuditLogQueryService _service;
    private readonly IAuditService _audit;
    private readonly ICurrentUser _currentUser;

    public AuditLogsController(
        IAuditLogQueryService service,
        IAuditService audit,
        ICurrentUser currentUser)
    {
        _service = service;
        _audit = audit;
        _currentUser = currentUser;
    }

    /// <summary>Filtered, sorted, server-paginated list of audit events.</summary>
    [HttpGet]
    [Permission(Permissions.AuditView)]
    [ProducesResponseType(typeof(ApiResponse<PaginatedResult<AuditLogListItemDto>>), 200)]
    public async Task<IActionResult> List([FromQuery] AuditLogQueryRequest request, CancellationToken cancellationToken)
    {
        var result = await _service.ListAsync(request, cancellationToken);
        return Ok(ApiResponse<PaginatedResult<AuditLogListItemDto>>.Ok(result));
    }

    /// <summary>
    /// Counts for the summary cards. Uses the same scope and filters as the
    /// list, so the numbers always reconcile with the visible rows.
    /// </summary>
    [HttpGet("summary")]
    [Permission(Permissions.AuditView)]
    [ProducesResponseType(typeof(ApiResponse<AuditLogSummaryDto>), 200)]
    public async Task<IActionResult> Summary([FromQuery] AuditLogQueryRequest request, CancellationToken cancellationToken)
    {
        var result = await _service.SummaryAsync(request, cancellationToken);
        return Ok(ApiResponse<AuditLogSummaryDto>.Ok(result));
    }

    /// <summary>Actor options for the filter, limited to the caller's scope.</summary>
    [HttpGet("actors")]
    [Permission(Permissions.AuditView)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<AuditActorDto>>), 200)]
    public async Task<IActionResult> Actors(CancellationToken cancellationToken)
    {
        var result = await _service.GetActorsAsync(cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<AuditActorDto>>.Ok(result));
    }

    /// <summary>Paginated trail for one business record.</summary>
    [HttpGet("entities/{entityType}/{entityId}")]
    [Permission(Permissions.AuditView)]
    [ProducesResponseType(typeof(ApiResponse<PaginatedResult<AuditLogListItemDto>>), 200)]
    public async Task<IActionResult> EntityHistory(
        string entityType,
        string entityId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        CancellationToken cancellationToken = default)
    {
        var result = await _service.EntityHistoryAsync(entityType, entityId, page, pageSize, cancellationToken);
        return Ok(ApiResponse<PaginatedResult<AuditLogListItemDto>>.Ok(result));
    }

    /// <summary>Full event detail, including the sanitized before/after diff.</summary>
    [HttpGet("{id:long}")]
    [Permission(Permissions.AuditViewDetail)]
    [ProducesResponseType(typeof(ApiResponse<AuditLogDetailDto>), 200)]
    [ProducesResponseType(typeof(ApiResponse), 404)]
    public async Task<IActionResult> Get(long id, CancellationToken cancellationToken)
    {
        var result = await _service.GetAsync(id, cancellationToken);
        return Ok(ApiResponse<AuditLogDetailDto>.Ok(result));
    }

    /// <summary>
    /// CSV export of the filtered result set. Capped server-side and recorded
    /// in the audit trail itself.
    /// </summary>
    [HttpGet("export")]
    [Permission(Permissions.AuditExport)]
    public async Task<IActionResult> Export([FromQuery] AuditLogQueryRequest request, CancellationToken cancellationToken)
    {
        var (content, fileName) = await _service.ExportAsync(request, cancellationToken);

        await _audit.WriteEventAsync(new AuditEvent
        {
            EntityType = "AuditLog",
            Action = "Export",
            ModuleCode = AuditModules.Security,
            EventType = AuditEventTypes.Security,
            Reason = $"Exported audit events ({request.FromUtc:O} to {request.ToUtc:O}).",
            PerformedBy = _currentUser.Username
        });

        return File(content, "text/csv", fileName);
    }
}
