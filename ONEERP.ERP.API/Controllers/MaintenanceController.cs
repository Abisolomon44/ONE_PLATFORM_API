using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ONEERP.ERP.API.Data;
using ONEERP.ERP.API.Services;

namespace ONEERP.ERP.API.Controllers;

[Authorize]
[ApiController]
[Route("api/maintenance")]
public sealed class MaintenanceController : ControllerBase
{
    private readonly IPlatformDbConnectionFactory _platform;
    private readonly TenantAccessor _tenant;
    private readonly ICurrentUser _user;

    public MaintenanceController(IPlatformDbConnectionFactory platform, TenantAccessor tenant, ICurrentUser user)
    { _platform = platform; _tenant = tenant; _user = user; }

    [HttpGet("status")]
    public async Task<IActionResult> Status(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_tenant.TenantCode))
            return Ok(new { active = false });

        const string sql = @"
            SELECT TOP 1 MaintenanceWindowId, Title, Message, StartsAt, EndsAt
            FROM (
                SELECT MaintenanceWindowId, Title, Message, StartsAt, EndsAt
                FROM dbo.MaintenanceWindows
                WHERE (Status IN (N'InProgress', N'Active') OR (Status = N'Scheduled' AND StartsAt <= SYSUTCDATETIME()))
                  AND (TenantId IS NULL OR TenantId = (SELECT TOP 1 TenantId FROM dbo.Tenants WHERE TenantCode = @tenantCode))
                  AND (EndsAt IS NULL OR EndsAt > SYSUTCDATETIME())
                UNION ALL
                SELECT -AnnouncementId AS MaintenanceWindowId, Title, Message, StartsAt, EndsAt
                FROM dbo.ServiceAnnouncements
                WHERE Status = N'Published'
                  AND Title LIKE N'Maintenance:%'
                  AND (TenantId IS NULL OR TenantId = (SELECT TOP 1 TenantId FROM dbo.Tenants WHERE TenantCode = @tenantCode))
                  AND (StartsAt IS NULL OR StartsAt <= SYSUTCDATETIME())
                  AND (EndsAt IS NULL OR EndsAt > SYSUTCDATETIME())
            ) activeMaintenance
            ORDER BY StartsAt DESC;";
        using var db = _platform.CreatePlatformConnection();
        var row = await db.QuerySingleOrDefaultAsync(sql, new { tenantCode = _tenant.TenantCode });
        return Ok(row is null ? new { active = false } : new { active = true, window = row });
    }
}
