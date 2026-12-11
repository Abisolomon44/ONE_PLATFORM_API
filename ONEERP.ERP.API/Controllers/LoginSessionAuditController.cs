using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ONEERP.ERP.API.Data;
using ONEERP.ERP.API.Services;
using ONEERP.Shared.Models;

namespace ONEERP.ERP.API.Controllers;

public sealed class LoginHistoryRow
{
    public long Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public string? DisplayName { get; set; }
    public DateTime OccurredAtUtc { get; set; }
    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }
    public string Outcome { get; set; } = string.Empty;
    public string? Reason { get; set; }
}

public sealed class LoginHistoryResult
{
    public IReadOnlyList<LoginHistoryRow> Items { get; set; } = [];
    public int TotalCount { get; set; }
    public int SuccessfulCount { get; set; }
    public int FailedCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}

/// <summary>Login events from the authenticated tenant's own database.</summary>
[Authorize]
[Route("api/login-session-audit")]
public sealed class LoginSessionAuditController(
    TenantAccessor tenant, ISqlHelper sql, INavigationService navigation, ICurrentUser user) : BaseController
{
    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] int days = 1,
        [FromQuery] string status = "All",
        [FromQuery] string? search = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25)
    {
        if (days is not (1 or 7 or 30) || page < 1 || pageSize is < 1 or > 100 ||
            status is not ("All" or "Success" or "Failed") || search?.Length > 100)
            return BadRequest(ApiResponse.Fail("Invalid login history filters."));

        // Use the same screen-level view entitlement as the sidebar and route guard.
        // The JWT's flat permission code can differ from the screen grant code.
        var menu = await navigation.GetNavigationAsync(
            user.UserId, user.TenantId, user.CompanyId, user.IsSuperAdmin);
        var canView = menu.Workspaces
            .SelectMany(workspace => workspace.Domains)
            .SelectMany(domain => domain.Modules)
            .SelectMany(module => module.SubModules)
            .SelectMany(subModule => subModule.Screens)
            .Any(screen => screen.Code == "LOGIN_SESSION_AUDIT" && screen.CanView);
        if (!canView)
            return StatusCode(403, ApiResponse.Fail("You do not have permission to view login history."));

        // TenantAccessor is resolved from the authenticated request. No tenant
        // identifier is accepted from the client or used in the SQL connection.
        using var connection = tenant.OpenTenantConnection();
        var fromUtc = DateTime.UtcNow.AddDays(-days);
        var searchLike = string.IsNullOrWhiteSpace(search) ? null : $"%{search.Trim()}%";
        var args = new { FromUtc = fromUtc, SearchLike = searchLike,
            Status = status, Offset = (long)(page - 1) * pageSize, PageSize = pageSize };

        const string baseWhere = @"
            FROM dbo.AuditLogs
            WHERE EntityName = 'User'
              AND [Action] IN ('Login', 'LoginFailed')
              AND PerformedDate >= @FromUtc
              AND (@SearchLike IS NULL OR PerformedBy LIKE @SearchLike
                   OR ActorDisplayName LIKE @SearchLike OR IpAddress LIKE @SearchLike)";

        var counts = await sql.QuerySingleOrDefaultAsync<LoginHistoryCounts>(connection,
            "SELECT COUNT(CASE WHEN [Action] = 'Login' THEN 1 END) AS SuccessfulCount, " +
            "COUNT(CASE WHEN [Action] = 'LoginFailed' THEN 1 END) AS FailedCount " + baseWhere, args)
            ?? new LoginHistoryCounts();

        var statusWhere = status switch
        {
            "Success" => " AND [Action] = 'Login'",
            "Failed" => " AND [Action] = 'LoginFailed'",
            _ => string.Empty
        };
        var total = await sql.ExecuteScalarAsync<int>(connection,
            "SELECT COUNT(*) " + baseWhere + statusWhere, args);
        var rows = (await sql.QueryAsync<LoginHistoryRow>(connection,
            @"SELECT AuditLogId AS Id, PerformedBy AS Username,
                     ActorDisplayName AS DisplayName, PerformedDate AS OccurredAtUtc,
                     IpAddress, CASE WHEN [Action] = 'Login' THEN 'Success' ELSE 'Failed' END AS Outcome,
                     Reason,
                     JSON_VALUE(CASE WHEN ISJSON(Metadata) = 1 THEN Metadata END,
                                '$.userAgent') AS UserAgent " + baseWhere + statusWhere +
            " ORDER BY PerformedDate DESC, AuditLogId DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY", args)).ToList();
        foreach (var row in rows)
            row.OccurredAtUtc = DateTime.SpecifyKind(row.OccurredAtUtc, DateTimeKind.Utc);

        return Ok(ApiResponse<LoginHistoryResult>.Ok(new LoginHistoryResult
        {
            Items = rows, TotalCount = total,
            SuccessfulCount = counts.SuccessfulCount, FailedCount = counts.FailedCount,
            Page = page, PageSize = pageSize
        }));
    }

    private sealed class LoginHistoryCounts
    {
        public int SuccessfulCount { get; set; }
        public int FailedCount { get; set; }
    }
}
