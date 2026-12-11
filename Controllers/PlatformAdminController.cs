using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Net;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using ONEERP.Platform.API.Data;
using ONEERP.Platform.API.DTOs;
using ONEERP.Platform.API.Services;
using ONEERP.Shared.Models;

namespace ONEERP.Platform.API.Controllers;

/// <summary>
/// Table-backed Platform Admin endpoints. Resource and column names are fixed
/// allowlists; request values are always SQL parameters. Sensitive columns are
/// deliberately absent from every response projection.
/// </summary>
[ApiController]
[Authorize]
[Route("api/platform")]
public sealed class PlatformAdminController : ControllerBase
{
    private readonly IDbConnectionFactory _connections;
    private readonly ICurrentUser _user;
    private readonly IAuditService _audit;
    private readonly IConfiguration _configuration;
    private readonly IWebHostEnvironment _environment;
    private readonly ITenantDatabaseResolver _tenantDatabaseResolver;
    private readonly ITenantService _tenantService;
    private readonly IMigrationScriptProvider _migrationScripts;
    private readonly IPlatformSettingsService _platformSettings;
    private readonly IPlatformTimeContextService _platformTimeContext;

    public PlatformAdminController(IDbConnectionFactory connections, ICurrentUser user, IAuditService audit, IConfiguration configuration, IWebHostEnvironment environment, ITenantDatabaseResolver tenantDatabaseResolver, ITenantService tenantService, IMigrationScriptProvider migrationScripts, IPlatformSettingsService platformSettings, IPlatformTimeContextService platformTimeContext)
    {
        _connections = connections;
        _user = user;
        _audit = audit;
        _configuration = configuration;
        _environment = environment;
        _tenantDatabaseResolver = tenantDatabaseResolver;
        _tenantService = tenantService;
        _migrationScripts = migrationScripts;
        _platformSettings = platformSettings;
        _platformTimeContext = platformTimeContext;
    }

    [HttpPost("settings/logo")]
    [Consumes("multipart/form-data")]
    [MigrationAuthorization("platform.settings.manage")]
    public Task<IActionResult> UploadLogo(IFormFile file) => SaveBrandAssetAsync(file, "logo");

    [HttpPost("settings/favicon")]
    [Consumes("multipart/form-data")]
    [MigrationAuthorization("platform.settings.manage")]
    public Task<IActionResult> UploadFavicon(IFormFile file) => SaveBrandAssetAsync(file, "favicon");

    private async Task<IActionResult> SaveBrandAssetAsync(IFormFile file, string assetName)
    {
        if (file is null || file.Length <= 0 || file.Length > 2 * 1024 * 1024)
            return BadRequest(ApiResponse.Fail("Choose a non-empty image smaller than 2 MB."));
        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        var allowed = new Dictionary<string, string> { [".png"] = "image/png", [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".webp"] = "image/webp", [".ico"] = "image/x-icon" };
        if (!allowed.TryGetValue(extension, out var contentType) || !file.ContentType.Equals(contentType, StringComparison.OrdinalIgnoreCase))
            return BadRequest(ApiResponse.Fail("Only PNG, JPEG, WebP, or ICO images are accepted."));
        var signature = new byte[12];
        await using (var input = file.OpenReadStream())
        {
            var signatureLength = await input.ReadAsync(signature, HttpContext.RequestAborted);
            var validSignature = extension switch
            {
                ".png" => signatureLength >= 8 && signature.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
                ".jpg" or ".jpeg" => signatureLength >= 3 && signature[0] == 255 && signature[1] == 216 && signature[2] == 255,
                ".webp" => signatureLength >= 12 && Encoding.ASCII.GetString(signature, 0, 4) == "RIFF" && Encoding.ASCII.GetString(signature, 8, 4) == "WEBP",
                ".ico" => signatureLength >= 4 && signature[0] == 0 && signature[1] == 0 && signature[2] == 1 && signature[3] == 0,
                _ => false
            };
            if (!validSignature) return BadRequest(ApiResponse.Fail("The uploaded file content does not match its image type."));
        }
        var directory = Path.Combine(_environment.WebRootPath ?? Path.Combine(_environment.ContentRootPath, "wwwroot"), "platform-assets");
        Directory.CreateDirectory(directory);
        var safeName = assetName + extension;
        var fullPath = Path.Combine(directory, safeName);
        await using (var output = System.IO.File.Create(fullPath)) await file.CopyToAsync(output, HttpContext.RequestAborted);
        var publicPath = "/platform-assets/" + safeName;
        using var db = _connections.CreatePlatformConnection();
        db.Open();
        await Dapper.SqlMapper.ExecuteAsync(db, @"
            IF EXISTS (SELECT 1 FROM dbo.Settings WHERE SettingKey = @key)
                UPDATE dbo.Settings SET SettingValue = @value, UpdatedBy = @actor, UpdatedDate = SYSUTCDATETIME() WHERE SettingKey = @key;
            ELSE INSERT dbo.Settings(SettingKey, SettingValue, UpdatedBy, UpdatedDate) VALUES(@key, @value, @actor, SYSUTCDATETIME());",
            new { key = "Platform." + assetName, value = publicPath, actor = _user.Username });
        await _audit.WriteAsync("Settings", "Platform." + assetName, "Upload", _user.Username);
        return Ok(ApiResponse<object>.Ok(new { Url = publicPath }, "Asset uploaded."));
    }

    [HttpGet("users")]
    [HttpGet("users/{userId:int}")]
    [HttpGet("countries")]
    [HttpGet("countries/{countryId:int}")]
    [HttpGet("currencies")]
    [HttpGet("currencies/{currencyId:int}")]
    [HttpGet("time-zones")]
    [HttpGet("time-zones/{timeZoneId:int}")]
    [HttpGet("languages")]
    [HttpGet("languages/{languageId:int}")]
    [HttpGet("states")]
    [HttpGet("states/{stateId:int}")]
    [HttpGet("cities")]
    [HttpGet("cities/{cityId:int}")]
    [HttpGet("business-types")]
    [HttpGet("business-types/{businessTypeId:int}")]
    [HttpGet("industry-types")]
    [HttpGet("industry-types/{industryTypeId:int}")]
    [HttpGet("business-categories")]
    [HttpGet("business-categories/{businessCategoryId:int}")]
    [HttpGet("settings")]
    [HttpGet("settings/general")]
    [HttpGet("settings/regional")]
    [HttpGet("subscription-policies")]
    [HttpGet("usage")]
    [HttpGet("roles")]
    [HttpGet("permissions")]
    [HttpGet("roles/{roleId:int}/permissions")]
    [HttpGet("tenants/{tenantId:int}/entitlements")]
    [HttpGet("tenants/{tenantId:int}/usage")]
    [HttpGet("tenants/{tenantId:int}/limits")]
    [HttpGet("tenants/{tenantId:int}/connection-status")]
    [HttpGet("tenants/{tenantId:int}/provisioning-history")]
    [HttpGet("tenants/{tenantId:int}/preload-preview")]
    [HttpGet("plans/{planId:int}/features")]
    [HttpGet("tenant-defaults")]
    [HttpGet("tenant-defaults/{settingId:int}")]
    [HttpGet("billing/settings")]
    [HttpGet("billing/invoices")]
    [HttpGet("billing/invoices/{invoiceId:long}")]
    [HttpGet("billing/payments")]
    [HttpGet("billing/payments/{paymentId:long}")]
    [HttpGet("billing/providers")]
    [HttpGet("security/policies")]
    [HttpGet("security/sessions")]
    [HttpGet("communication/providers")]
    [HttpGet("communication/templates")]
    [HttpGet("integrations/providers")]
    [HttpGet("api-credentials")]
    [HttpGet("webhooks")]
    [HttpGet("audit-logs")]
    [HttpGet("audit-logs/{auditLogId:long}")]
    [HttpGet("compliance/policies")]
    [HttpGet("system/health")]
    [HttpGet("system/migrations")]
    [HttpGet("settings/time-context")]
    [HttpGet("system/backups/policies")]
    [HttpGet("maintenance")]
    [HttpGet("maintenance/windows")]
    [HttpGet("maintenance/history")]
    [HttpGet("support/settings")]
    [HttpGet("announcements")]
    [HttpGet("announcements/{announcementId:long}")]
    public async Task<IActionResult> Get([FromQuery] int page = 1, [FromQuery] int pageSize = 25, [FromQuery] string? search = null,
        [FromQuery] string? sortBy = null, [FromQuery] bool sortDescending = true, [FromQuery] bool? isActive = null,
        [FromQuery] int? countryId = null, [FromQuery] int? stateId = null)
    {
        var path = PlatformRelativePath();
        if (!AuthorizePath(path, HttpMethods.Get)) return StatusCode(StatusCodes.Status403Forbidden, ApiResponse.Fail("You do not have permission to view this platform resource."));
        var parts = Parts(path);

        if (Eq(parts, "maintenance", "windows") && (page < 1 || pageSize < 1 || pageSize > 100))
            return BadRequest(ApiResponse.Fail("Page must be at least 1 and PageSize must be between 1 and 100."));
        if (Eq(parts, "maintenance", "windows"))
            await ExpireMaintenanceWindowsAsync();

        if (Eq(parts, "settings", "general"))
            return Ok(ApiResponse<GeneralDefaultsDto>.Ok(await _platformSettings.GetGeneralAsync()));
        if (Eq(parts, "settings", "regional"))
            return Ok(ApiResponse<RegionalSettingsDto>.Ok(await _platformSettings.GetRegionalAsync()));
        if (Eq(parts, "settings", "time-context"))
            return Ok(ApiResponse<PlatformTimeContextDto>.Ok(await _platformTimeContext.GetAsync()));

        if (Eq(parts, "roles"))
            return await GetPlatformRolesAsync();
        if (Eq(parts, "permissions"))
            return await GetPlatformPermissionsAsync();
        if (parts.Length == 3 && Eq(parts[0], "roles") && Eq(parts[2], "permissions") && int.TryParse(parts[1], out var roleId))
            return await GetRolePermissionsAsync(roleId);
        if (Eq(parts, "system", "health"))
            return await HealthAsync();
        if (parts.Length == 3 && Eq(parts[0], "tenants") && Eq(parts[2], "limits") && int.TryParse(parts[1], out var limitsTenant))
            return await TenantLimitsAsync(limitsTenant);
        if (Eq(parts, "usage")) return await UsageSummaryAsync(null);
        if (parts.Length == 3 && Eq(parts[0], "tenants") && Eq(parts[2], "usage") && int.TryParse(parts[1], out var usageTenant))
            return await UsageSummaryAsync(usageTenant);
        if (parts.Length == 3 && Eq(parts[0], "tenants") && Eq(parts[2], "connection-status") && int.TryParse(parts[1], out var statusTenant))
            return await TenantConnectionStatusAsync(statusTenant);

        var route = Resolve(parts);
        if (route is null) return NotFound(ApiResponse.Fail("Unknown platform API resource."));
        return await SelectAsync(route, page, pageSize, search, sortBy, sortDescending, isActive, countryId, stateId);
    }

    private async Task ExpireMaintenanceWindowsAsync()
    {
        using var db = _connections.CreatePlatformConnection();
        db.Open();
        using var tx = db.BeginTransaction();
        var expired = (await Dapper.SqlMapper.QueryAsync<long>(db, @"
            UPDATE dbo.MaintenanceWindows
            SET Status = 'Expired'
            OUTPUT inserted.MaintenanceWindowId
            WHERE Status IN ('Scheduled','InProgress','Active')
              AND EndsAt IS NOT NULL
              AND EndsAt <= SYSUTCDATETIME();", transaction: tx)).ToArray();
        foreach (var id in expired)
            await Dapper.SqlMapper.ExecuteAsync(db, @"
                INSERT dbo.MaintenanceHistory(MaintenanceWindowId, TenantId, Action, ActorId, ActionAt, Details)
                SELECT MaintenanceWindowId, TenantId, 'Expire', 'system', SYSUTCDATETIME(), 'Automatically expired after EndsAt.'
                FROM dbo.MaintenanceWindows WHERE MaintenanceWindowId=@id;", new { id }, tx);
        tx.Commit();
    }

    [HttpPost("users")]
    [HttpPost("countries")]
    [HttpPost("countries/{countryId:int}/activate")]
    [HttpPost("countries/{countryId:int}/deactivate")]
    [HttpPost("currencies")]
    [HttpPost("currencies/{currencyId:int}/activate")]
    [HttpPost("currencies/{currencyId:int}/deactivate")]
    [HttpPost("time-zones")]
    [HttpPost("time-zones/{timeZoneId:int}/activate")]
    [HttpPost("time-zones/{timeZoneId:int}/deactivate")]
    [HttpPost("languages")]
    [HttpPost("languages/{languageId:int}/activate")]
    [HttpPost("languages/{languageId:int}/deactivate")]
    [HttpPost("states")]
    [HttpPost("states/{stateId:int}/activate")]
    [HttpPost("states/{stateId:int}/deactivate")]
    [HttpPost("cities")]
    [HttpPost("cities/{cityId:int}/activate")]
    [HttpPost("cities/{cityId:int}/deactivate")]
    [HttpPost("business-types")]
    [HttpPost("business-types/{businessTypeId:int}/activate")]
    [HttpPost("business-types/{businessTypeId:int}/deactivate")]
    [HttpPost("industry-types")]
    [HttpPost("industry-types/{industryTypeId:int}/activate")]
    [HttpPost("industry-types/{industryTypeId:int}/deactivate")]
    [HttpPost("business-categories")]
    [HttpPost("business-categories/{businessCategoryId:int}/activate")]
    [HttpPost("business-categories/{businessCategoryId:int}/deactivate")]
    [HttpPost("users/{userId:int}/activate")]
    [HttpPost("users/{userId:int}/deactivate")]
    [HttpPost("security/sessions/{sessionId:long}/revoke")]
    [HttpPost("tenants/{tenantId:int}/activate")]
    [HttpPost("tenants/{tenantId:int}/suspend")]
    [HttpPost("tenants/{tenantId:int}/provision")]
    [HttpPost("tenants/{tenantId:int}/provisioning-retry")]
    [HttpPost("tenants/{tenantId:int}/preload-defaults")]
    [HttpPost("plans/{planId:int}/activate")]
    [HttpPost("plans/{planId:int}/deactivate")]
    [HttpPost("subscriptions/{subscriptionId:int}/renew")]
    [HttpPost("subscriptions/{subscriptionId:int}/cancel")]
    [HttpPost("subscriptions/{subscriptionId:int}/upgrade")]
    [HttpPost("subscriptions/{subscriptionId:int}/downgrade")]
    [HttpPost("tenant-defaults")]
    [HttpPost("billing/invoices")]
    [HttpPost("billing/providers")]
    [HttpPost("billing/providers/{providerId:int}/test")]
    [HttpPost("communication/providers")]
    [HttpPost("communication/providers/{providerId:int}/test")]
    [HttpPost("communication/templates")]
    [HttpPost("communication/templates/{templateId:long}/preview")]
    [HttpPost("integrations/providers")]
    [HttpPost("api-credentials")]
    [HttpPost("api-credentials/{credentialId:long}/revoke")]
    [HttpPost("webhooks")]
    [HttpPost("webhooks/{webhookId:long}/test")]
    [HttpPost("system/migrations/run")]
    [HttpPost("system/backups")]
    [HttpPost("maintenance/windows")]
    [HttpPost("maintenance/windows/{maintenanceWindowId:long}/start")]
    [HttpPost("maintenance/windows/{maintenanceWindowId:long}/complete")]
    [HttpPost("maintenance/windows/{maintenanceWindowId:long}/cancel")]
    [HttpPost("maintenance/windows/{maintenanceWindowId:long}/extend")]
    [HttpPost("maintenance/enable")]
    [HttpPost("maintenance/disable")]
    [HttpPost("announcements")]
    [HttpPost("announcements/{announcementId:long}/publish")]
    [HttpPost("announcements/{announcementId:long}/archive")]
    public async Task<IActionResult> Post([FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] JsonElement body)
    {
        var path = PlatformRelativePath();
        if (!AuthorizePath(path, HttpMethods.Post)) return StatusCode(StatusCodes.Status403Forbidden, ApiResponse.Fail("You do not have permission to modify this platform resource."));
        var parts = Parts(path);
        if (parts.Length == 0) return NotFound(ApiResponse.Fail("A platform API operation is required."));

        if (Eq(parts, "api-credentials")) return await CreateCredentialAsync(body);
        if (parts.Length >= 2 && Eq(parts[0], "api-credentials") && parts[^1] == "revoke")
            return await RunActionAsync(parts, "revoke", body);
        if (parts.Length == 4 && Eq(parts[0], "communication") && Eq(parts[1], "templates") && parts[3] == "preview" && int.TryParse(parts[2], out var templateId))
            return await PreviewTemplateAsync(templateId, body);
        if (parts.Length >= 2 && parts[^1] is "test" or "preview")
            return Conflict(ApiResponse.Fail("No provider test or template preview adapter is configured."));
        if (Eq(parts, "system", "backups"))
            return Conflict(ApiResponse.Fail("No approved backup execution provider is configured."));
        if (Eq(parts, "system", "migrations", "run"))
            return await RunPlatformSchemaAsync(body);
        if (Eq(parts, "maintenance", "windows"))
            return await CreateMaintenanceWindowAsync(body);
        if (parts.Length == 4 && Eq(parts[..2], "maintenance", "windows") && long.TryParse(parts[2], out var maintenanceWindowId))
            return await TransitionMaintenanceWindowAsync(maintenanceWindowId, parts[3], body);
        if (parts.Length == 3 && Eq(parts[0], "tenants") && int.TryParse(parts[1], out var tenantId))
        {
            if (parts[2] == "provision")
                return await ProvisionTenantAsync(tenantId);
            if (parts[2] == "provisioning-retry")
                return await ProvisionTenantAsync(tenantId);
            if (parts[2] == "preload-defaults")
                return await PreloadDefaultsAsync(tenantId);
        }

        if (IsAction(parts[^1])) return await RunActionAsync(parts, parts[^1], body);
        if (!IsCreateRoute(parts)) return StatusCode(StatusCodes.Status405MethodNotAllowed, ApiResponse.Fail("This operation is not available for the selected platform resource."));
        var route = Resolve(parts);
        if (route is null || route.Id is not null) return NotFound(ApiResponse.Fail("Unknown platform API resource."));
        return await InsertAsync(route, body);
    }

    private async Task<IActionResult> CreateMaintenanceWindowAsync(JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object)
            return BadRequest(ApiResponse.Fail("A maintenance JSON object is required."));
        if (TryProperty(body, "CreatedBy", out _))
            return BadRequest(ApiResponse.Fail("CreatedBy is set from the authenticated user and must not be supplied."));

        var title = GetString(body, "Title")?.Trim();
        var message = GetString(body, "Message")?.Trim();
        var status = GetString(body, "Status")?.Trim() ?? "Draft";
        var reason = GetString(body, "Reason")?.Trim();
        if (string.IsNullOrWhiteSpace(title) || title.Length > 200)
            return BadRequest(ApiResponse.Fail("Title is required and must be at most 200 characters."));
        if (string.IsNullOrWhiteSpace(message) || message.Length > 1000)
            return BadRequest(ApiResponse.Fail("Message is required and must be at most 1000 characters."));
        if (reason?.Length > 500)
            return BadRequest(ApiResponse.Fail("Reason must be at most 500 characters."));
        if (status is not ("Draft" or "Scheduled"))
            return BadRequest(ApiResponse.Fail("Initial status must be Draft or Scheduled."));

        if (TryProperty(body, "Scope", out var scopeValue) && scopeValue.ValueKind != JsonValueKind.String)
            return BadRequest(ApiResponse.Fail("Scope must be Global or Tenant."));
        var scope = GetString(body, "Scope")?.Trim();
        if (scope is not null && scope is not ("Global" or "Tenant"))
            return BadRequest(ApiResponse.Fail("Scope must be Global or Tenant."));
        int? tenantId = null;
        if (TryProperty(body, "TenantId", out var tenantValue) && tenantValue.ValueKind != JsonValueKind.Null)
        {
            if (tenantValue.ValueKind != JsonValueKind.Number || !tenantValue.TryGetInt32(out var parsedTenantId) || parsedTenantId <= 0)
                return BadRequest(ApiResponse.Fail("TenantId must be a positive integer."));
            tenantId = parsedTenantId;
        }
        if (scope == "Tenant" && tenantId is null || scope == "Global" && tenantId is not null)
            return BadRequest(ApiResponse.Fail("Scope and TenantId do not match."));

        if (!TryMaintenanceInstant(body, "StartsAt", out var startsAt) ||
            !TryMaintenanceInstant(body, "EndsAt", out var endsAt))
            return BadRequest(ApiResponse.Fail("StartsAt and EndsAt must be valid ISO 8601 dates with a UTC offset."));
        if (endsAt <= startsAt)
            return BadRequest(ApiResponse.Fail("EndsAt must be after StartsAt."));
        if (string.IsNullOrWhiteSpace(_user.Username))
            return Unauthorized(ApiResponse.Fail("An authenticated platform user is required."));

        using var db = _connections.CreatePlatformConnection();
        db.Open();
        using var tx = db.BeginTransaction();
        if (tenantId is not null)
        {
            var exists = await Dapper.SqlMapper.ExecuteScalarAsync<int>(db,
                "SELECT COUNT(1) FROM dbo.Tenants WHERE TenantId=@tenantId AND Status='Active' AND IsDeleted=0;",
                new { tenantId }, tx);
            if (exists == 0)
                return BadRequest(ApiResponse.Fail("TenantId must reference an active tenant."));
        }

        var id = await Dapper.SqlMapper.ExecuteScalarAsync<long>(db, @"
            INSERT dbo.MaintenanceWindows(TenantId, Title, Message, StartsAt, EndsAt, Status, Reason, CreatedBy)
            VALUES (@tenantId, @title, @message, @startsAt, @endsAt, @status, @reason, @actor);
            SELECT CAST(SCOPE_IDENTITY() AS bigint);",
            new { tenantId, title, message, startsAt = startsAt.UtcDateTime, endsAt = endsAt.UtcDateTime,
                status, reason, actor = _user.Username }, tx);
        await Dapper.SqlMapper.ExecuteAsync(db, @"
            INSERT dbo.ServiceAnnouncements(TenantId, Title, Message, StartsAt, EndsAt, Status, TargetAudience, CreatedBy)
            VALUES (@tenantId, @title, @message, @startsAt, @endsAt, 'Published',
                    CASE WHEN @tenantId IS NULL THEN 'Global' ELSE 'Tenant' END, @actor);",
            new { tenantId, title = $"Maintenance: {title}", message, startsAt = startsAt.UtcDateTime, endsAt = endsAt.UtcDateTime, actor = _user.Username }, tx);
        await Dapper.SqlMapper.ExecuteAsync(db, @"
            INSERT dbo.MaintenanceHistory(MaintenanceWindowId, TenantId, Action, ActorId, ActionAt, Details)
            VALUES (@id, @tenantId, 'Create', @actor, SYSUTCDATETIME(), @details);",
            new { id, tenantId, actor = _user.Username,
                details = JsonSerializer.Serialize(new { Status = status, StartsAt = startsAt.UtcDateTime, EndsAt = endsAt.UtcDateTime }) }, tx);
        tx.Commit();
        await _audit.WriteAsync("MaintenanceWindow", id.ToString(), "Create", _user.Username, tenantId);
        return Ok(ApiResponse<object>.Ok(new { MaintenanceWindowId = id, Status = status }, "Maintenance window created."));
    }

    private static bool TryMaintenanceInstant(JsonElement body, string name, out DateTimeOffset instant)
    {
        instant = default;
        var value = GetString(body, name);
        return value is not null && Regex.IsMatch(value, @"(?:Z|[+-]\d{2}:\d{2})$", RegexOptions.IgnoreCase) &&
            DateTimeOffset.TryParse(value, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out instant);
    }

    private async Task<IActionResult> TransitionMaintenanceWindowAsync(long id, string action, JsonElement body)
    {
        if (action is not ("start" or "complete" or "cancel" or "extend"))
            return NotFound(ApiResponse.Fail("Unknown maintenance lifecycle action."));

        using var db = _connections.CreatePlatformConnection();
        db.Open();
        using var tx = db.BeginTransaction();
        var current = await Dapper.SqlMapper.QueryFirstOrDefaultAsync<dynamic>(db, @"
            SELECT MaintenanceWindowId, Status, StartsAt, EndsAt
            FROM dbo.MaintenanceWindows WITH (UPDLOCK, ROWLOCK)
            WHERE MaintenanceWindowId = @id;", new { id }, tx);
        if (current is null) return NotFound(ApiResponse.Fail("Maintenance window was not found."));

        var oldStatus = (string)current.Status;
        var newStatus = action switch
        {
            "start" when oldStatus is "Scheduled" or "Draft" => "InProgress",
            "complete" when oldStatus == "InProgress" => "Completed",
            "cancel" when oldStatus is "Draft" or "Scheduled" => "Cancelled",
            "extend" when oldStatus == "InProgress" => "InProgress",
            _ => null
        };
        if (newStatus is null)
            return Conflict(ApiResponse.Fail($"Cannot perform '{action}' while maintenance is '{oldStatus}'."));

        DateTime? endAt = null;
        if (action == "extend")
        {
            if (!TryProperty(body, "EndsAt", out var endValue) || endValue.ValueKind != JsonValueKind.String || !DateTime.TryParse(endValue.GetString(), out var parsedEnd))
                return BadRequest(ApiResponse.Fail("A valid EndsAt value is required to extend maintenance."));
            endAt = parsedEnd.ToUniversalTime();
            if (endAt <= (DateTime)current.StartsAt) return BadRequest(ApiResponse.Fail("Maintenance end must be after its start."));
        }

        var sql = action switch
        {
            "start" => "UPDATE dbo.MaintenanceWindows SET Status='InProgress', StartsAt=COALESCE(StartsAt,SYSUTCDATETIME()) WHERE MaintenanceWindowId=@id;",
            "complete" => "UPDATE dbo.MaintenanceWindows SET Status='Completed', EndsAt=COALESCE(EndsAt,SYSUTCDATETIME()) WHERE MaintenanceWindowId=@id;",
            "cancel" => "UPDATE dbo.MaintenanceWindows SET Status='Cancelled' WHERE MaintenanceWindowId=@id;",
            _ => "UPDATE dbo.MaintenanceWindows SET EndsAt=@endAt WHERE MaintenanceWindowId=@id;"
        };
        await Dapper.SqlMapper.ExecuteAsync(db, sql, new { id, endAt }, tx);
        await Dapper.SqlMapper.ExecuteAsync(db, @"
            INSERT dbo.MaintenanceHistory(MaintenanceWindowId, TenantId, Action, ActorId, ActionAt, Details)
            SELECT MaintenanceWindowId, TenantId, @action, @actor, SYSUTCDATETIME(), @details
            FROM dbo.MaintenanceWindows WHERE MaintenanceWindowId=@id;", new { id, action = action[..1].ToUpperInvariant() + action[1..], actor = _user.Username, details = JsonSerializer.Serialize(new { PreviousStatus = oldStatus, NewStatus = newStatus, EndAt = endAt }) }, tx);
        tx.Commit();
        await _audit.WriteAsync("MaintenanceWindow", id.ToString(), action, _user.Username);
        return Ok(ApiResponse<object>.Ok(new { MaintenanceWindowId = id, Status = newStatus }, "Maintenance lifecycle operation completed."));
    }

    private async Task<IActionResult> RunPlatformSchemaAsync(JsonElement body)
    {
        if (!TryProperty(body, "ConfirmSchemaChanges", out var confirmation) || confirmation.ValueKind != JsonValueKind.True)
            return BadRequest(ApiResponse.Fail("ConfirmSchemaChanges must be true after reviewing the platform schema change warning."));

        // Only explicitly approved embedded platform scripts can run here. SQL text and
        // connection details remain server-controlled; tenant SQL files cannot use this route.
        var scriptName = TryProperty(body, "ScriptName", out var scriptValue) && scriptValue.ValueKind == JsonValueKind.String
            ? scriptValue.GetString()
            : "platform_schema.sql";
        if (scriptName is not ("platform_legacy_columns_compatibility.sql" or "platform_schema.sql" or "platform_common_masters.sql" or "platform_state_city_master.sql" or "india_state_city_seed.sql" or "platform_support_core.sql" or "platform_version_control.sql"))
            return BadRequest(ApiResponse.Fail("Select an approved platform schema script."));
        var script = _migrationScripts.GetScript(scriptName);
        var batches = Regex.Split(script, @"(?im)^\s*GO\s*(?:--.*)?$")
            .Where(batch => !string.IsNullOrWhiteSpace(batch)).ToArray();
        using var db = _connections.CreatePlatformConnection();
        db.Open();
        var lockResult = await Dapper.SqlMapper.ExecuteScalarAsync<int>(db,
            "DECLARE @result int; EXEC @result = sys.sp_getapplock @Resource=N'ONEERP_PLATFORM_SCHEMA_MIGRATION', @LockMode='Exclusive', @LockOwner='Session', @LockTimeout=0; SELECT @result;");
        if (lockResult < 0) return Conflict(ApiResponse.Fail("A platform schema migration is already running."));
        var lockHeld = true;

        var startedAt = DateTime.UtcNow;
        var checksum = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(script))).ToLowerInvariant();
        long? migrationRunId = null;
        try
        {
            var trackingExists = await Dapper.SqlMapper.ExecuteScalarAsync<int>(db, "SELECT CASE WHEN OBJECT_ID(N'dbo.PlatformSchemaMigrationRuns',N'U') IS NULL THEN 0 ELSE 1 END;");
            if (trackingExists == 1)
                migrationRunId = await Dapper.SqlMapper.ExecuteScalarAsync<long>(db,
                    "INSERT dbo.PlatformSchemaMigrationRuns(ScriptName,ScriptChecksumSha256,Status,BatchCount,StartedAtUtc,PerformedBy) OUTPUT INSERTED.MigrationRunId VALUES(@scriptName,@checksum,N'RUNNING',@count,@startedAt,@actor);",
                    new { scriptName, checksum, count=batches.Length, startedAt, actor=_user.Username });
            foreach (var batch in batches)
                await Dapper.SqlMapper.ExecuteAsync(db, batch, commandTimeout: 300);
            var completedAt = DateTime.UtcNow;
            trackingExists = await Dapper.SqlMapper.ExecuteScalarAsync<int>(db, "SELECT CASE WHEN OBJECT_ID(N'dbo.PlatformSchemaMigrationRuns',N'U') IS NULL THEN 0 ELSE 1 END;");
            if (trackingExists == 1)
            {
                if (migrationRunId.HasValue)
                    await Dapper.SqlMapper.ExecuteAsync(db, "UPDATE dbo.PlatformSchemaMigrationRuns SET Status=N'SUCCEEDED',CompletedAtUtc=@completedAt WHERE MigrationRunId=@id;", new { completedAt, id=migrationRunId.Value });
                else
                    await Dapper.SqlMapper.ExecuteAsync(db, "INSERT dbo.PlatformSchemaMigrationRuns(ScriptName,ScriptChecksumSha256,Status,BatchCount,StartedAtUtc,CompletedAtUtc,PerformedBy) VALUES(@scriptName,@checksum,N'SUCCEEDED',@count,@startedAt,@completedAt,@actor);", new { scriptName, checksum, count=batches.Length, startedAt, completedAt, actor=_user.Username });
            }
            await _audit.WriteAsync("PlatformSchema", "ONEERP_PLATFORM", "MigrationRun", _user.Username,
                newValues: JsonSerializer.Serialize(new { BatchCount = batches.Length, StartedAt = startedAt, CompletedAt = completedAt }));
            return Ok(ApiResponse<object>.Ok(new
            {
                DatabaseName = "ONEERP_PLATFORM", BatchesExecuted = batches.Length,
                StartedAt = startedAt, CompletedAt = completedAt, Status = "SUCCESS",
                Message = "Platform schema script completed."
            }));
        }
        catch (Exception ex)
        {
            try
            {
                var trackingExists = await Dapper.SqlMapper.ExecuteScalarAsync<int>(db, "SELECT CASE WHEN OBJECT_ID(N'dbo.PlatformSchemaMigrationRuns',N'U') IS NULL THEN 0 ELSE 1 END;");
                if (trackingExists == 1)
                {
                    var message = ex.Message.Length>1000 ? ex.Message[..1000] : ex.Message;
                    if (migrationRunId.HasValue)
                        await Dapper.SqlMapper.ExecuteAsync(db, "UPDATE dbo.PlatformSchemaMigrationRuns SET Status=N'FAILED',CompletedAtUtc=SYSUTCDATETIME(),ErrorType=@type,ErrorMessage=@message WHERE MigrationRunId=@id;", new { type=ex.GetType().Name, message, id=migrationRunId.Value });
                    else
                        await Dapper.SqlMapper.ExecuteAsync(db, "INSERT dbo.PlatformSchemaMigrationRuns(ScriptName,ScriptChecksumSha256,Status,BatchCount,StartedAtUtc,CompletedAtUtc,PerformedBy,ErrorType,ErrorMessage) VALUES(@scriptName,@checksum,N'FAILED',@count,@startedAt,SYSUTCDATETIME(),@actor,@type,@message);", new { scriptName, checksum, count=batches.Length, startedAt, actor=_user.Username, type=ex.GetType().Name, message });
                }
            }
            catch { /* Preserve the original migration failure if tracking is unavailable. */ }
            await _audit.WriteAsync("PlatformSchema", "ONEERP_PLATFORM", "MigrationFailed", _user.Username,
                newValues: JsonSerializer.Serialize(new { BatchCount = batches.Length, StartedAt = startedAt, Error = ex.GetType().Name }));
            throw;
        }
        finally
        {
            if (lockHeld)
            {
                // Release in the same database context in which the session lock
                // was acquired. Switching to master changes the lock namespace.
                await Dapper.SqlMapper.ExecuteAsync(db,
                    "EXEC sys.sp_releaseapplock @Resource=N'ONEERP_PLATFORM_SCHEMA_MIGRATION', @LockOwner='Session';");
            }
        }
    }

    [HttpPut("settings")]
    [HttpPut("settings/general")]
    [HttpPut("settings/regional")]
    [HttpPut("users/{userId:int}")]
    [HttpPut("countries/{countryId:int}")]
    [HttpPut("currencies/{currencyId:int}")]
    [HttpPut("time-zones/{timeZoneId:int}")]
    [HttpPut("languages/{languageId:int}")]
    [HttpPut("states/{stateId:int}")]
    [HttpPut("cities/{cityId:int}")]
    [HttpPut("business-types/{businessTypeId:int}")]
    [HttpPut("industry-types/{industryTypeId:int}")]
    [HttpPut("business-categories/{businessCategoryId:int}")]
    [HttpPut("tenants/{tenantId:int}/entitlements")]
    [HttpPut("plans/{planId:int}/features")]
    [HttpPut("subscription-policies")]
    [HttpPut("tenant-defaults/{settingId:int}")]
    [HttpPut("billing/settings")]
    [HttpPut("billing/providers/{providerId:int}")]
    [HttpPut("security/policies")]
    [HttpPut("roles/{roleId:int}/permissions")]
    [HttpPut("communication/providers/{providerId:int}")]
    [HttpPut("communication/templates/{templateId:long}")]
    [HttpPut("integrations/providers/{providerId:int}")]
    [HttpPut("webhooks/{webhookId:long}")]
    [HttpPut("compliance/policies")]
    [HttpPut("maintenance")]
    [HttpPut("support/settings")]
    [HttpPut("announcements/{announcementId:long}")]
    public async Task<IActionResult> Put([FromBody] JsonElement body)
    {
        var path = PlatformRelativePath();
        if (!AuthorizePath(path, HttpMethods.Put)) return StatusCode(StatusCodes.Status403Forbidden, ApiResponse.Fail("You do not have permission to modify this platform resource."));
        var parts = Parts(path);

        if (Eq(parts, "settings", "general"))
        {
            var request = JsonSerializer.Deserialize<UpdateGeneralDefaultsRequest>(body.GetRawText(), new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if (request is null) return BadRequest(ApiResponse.Fail("General defaults are required."));
            return Ok(ApiResponse<GeneralDefaultsDto>.Ok(await _platformSettings.UpdateGeneralAsync(request, _user.Username), "General defaults saved."));
        }
        if (Eq(parts, "settings", "regional"))
        {
            var request = JsonSerializer.Deserialize<UpdateRegionalSettingsRequest>(body.GetRawText(), new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if (request is null) return BadRequest(ApiResponse.Fail("Regional settings are required."));
            return Ok(ApiResponse<RegionalSettingsDto>.Ok(await _platformSettings.UpdateRegionalAsync(request, _user.Username), "Regional settings saved."));
        }

        if (Eq(parts, "settings")) return await UpsertSettingsAsync(body);
        if (Eq(parts, "subscription-policies")) return await UpsertSingletonAsync("subscription-policies", body);
        if (Eq(parts, "security", "policies")) return await UpsertSingletonAsync("security/policies", body);
        if (Eq(parts, "compliance", "policies")) return await UpsertSingletonAsync("compliance/policies", body);
        if (Eq(parts, "maintenance")) return await UpsertSingletonAsync("maintenance", body);
        if (Eq(parts, "support", "settings")) return await UpsertSingletonAsync("support/settings", body);
        if (parts.Length == 3 && Eq(parts[0], "plans") && parts[2] == "features" && int.TryParse(parts[1], out var planId))
            return await ReplacePlanFeaturesAsync(planId, body);
        if (parts.Length == 3 && Eq(parts[0], "tenants") && parts[2] == "entitlements" && int.TryParse(parts[1], out var tenantId))
            return await ReplaceTenantEntitlementsAsync(tenantId, body);
        if (parts.Length == 3 && Eq(parts[0], "roles") && parts[2] == "permissions" && int.TryParse(parts[1], out var roleId))
            return await ReplaceRolePermissionsAsync(roleId, body);

        if (!IsUpdateRoute(parts)) return StatusCode(StatusCodes.Status405MethodNotAllowed, ApiResponse.Fail("This operation is not available for the selected platform resource."));
        var route = Resolve(parts);
        if (route is null || route.Id is null) return NotFound(ApiResponse.Fail("Unknown platform API resource."));
        return await UpdateAsync(route, body);
    }

    [HttpDelete("tenant-defaults/{settingId:int}")]
    [HttpDelete("users/{userId:int}")]
    public async Task<IActionResult> Delete()
    {
        var path = PlatformRelativePath();
        if (!AuthorizePath(path, HttpMethods.Delete)) return StatusCode(StatusCodes.Status403Forbidden, ApiResponse.Fail("You do not have permission to modify this platform resource."));
        var parts = Parts(path);
        if (parts.Length == 2 && Eq(parts[0], "users") && int.TryParse(parts[1], out var userId))
            return await DeletePlatformUserAsync(userId);
        if (parts.Length != 2 || !Eq(parts[0], "tenant-defaults") || !int.TryParse(parts[1], out _))
            return StatusCode(StatusCodes.Status405MethodNotAllowed, ApiResponse.Fail("Only tenant defaults can be deactivated through DELETE."));
        var route = Resolve(parts);
        if (route is null || route.Id is null) return NotFound(ApiResponse.Fail("Unknown platform API resource."));
        return await DeactivateAsync(route);
    }

    private async Task<IActionResult> DeletePlatformUserAsync(int userId)
    {
        if (userId == _user.UserId) return Conflict(ApiResponse.Fail("You cannot delete your own platform account."));
        using var db = _connections.CreatePlatformConnection();
        db.Open();
        using var transaction = db.BeginTransaction();
        var target = await Dapper.SqlMapper.QueryFirstOrDefaultAsync<(string Role, bool IsActive)>(db,
            "SELECT Role, IsActive FROM dbo.PlatformUsers WHERE PlatformUserId = @userId AND IsDeleted = 0;",
            new { userId }, transaction);
        if (target == default) return NotFound(ApiResponse.Fail("Platform user was not found."));
        var isAdminRole = new[] { "PlatformAdmin", "SuperAdmin", "Administrator" }.Contains(target.Role, StringComparer.OrdinalIgnoreCase);
        if (target.IsActive && isAdminRole)
        {
            var remainingAdmins = await Dapper.SqlMapper.ExecuteScalarAsync<int>(db, @"
                SELECT COUNT(1) FROM dbo.PlatformUsers
                WHERE IsDeleted = 0 AND IsActive = 1 AND PlatformUserId <> @userId
                  AND Role IN (N'PlatformAdmin', N'SuperAdmin', N'Administrator');", new { userId }, transaction);
            if (remainingAdmins == 0) return Conflict(ApiResponse.Fail("The last active platform administrator cannot be deleted."));
        }
        await Dapper.SqlMapper.ExecuteAsync(db, @"
            UPDATE dbo.PlatformUsers SET IsDeleted = 1, IsActive = 0, ModifiedBy = @actor, ModifiedDate = SYSUTCDATETIME()
            WHERE PlatformUserId = @userId AND IsDeleted = 0;
            UPDATE dbo.RefreshTokens SET IsRevoked = 1, RevokedDate = SYSUTCDATETIME()
            WHERE PlatformUserId = @userId AND IsRevoked = 0;", new { userId, actor = _user.Username }, transaction);
        transaction.Commit();
        await _audit.WriteAsync("PlatformUsers", userId.ToString(), "Delete", _user.Username);
        return Ok(ApiResponse.Ok("Platform user deleted and active sessions revoked."));
    }

    private bool AuthorizePath(string path, string method)
    {
        var parts = Parts(path);
        if (method == HttpMethods.Get && parts.Length > 0 &&
            (parts[0] is "business-types" or "industry-types" or "business-categories") &&
            _user.HasPermission("platform.tenants.manage"))
            return true;
        if (parts.Length > 0 && Eq(parts[0], "tenants"))
        {
            var detail = parts.Length > 2 ? parts[2].ToLowerInvariant() : string.Empty;
            var tenantPermission = detail switch
            {
                "entitlements" or "limits" => method == HttpMethods.Get ? "platform.entitlements.view" : "platform.entitlements.manage",
                "usage" => "platform.usage.view",
                "preload-preview" or "preload-defaults" => method == HttpMethods.Get ? "platform.settings.view" : "platform.tenants.provision",
                "provision" or "provisioning-retry" => "platform.tenants.provision",
                "provisioning-history" or "connection-status" => "platform.tenants.view",
                _ => method == HttpMethods.Get ? "platform.tenants.view" : "platform.tenants.manage"
            };
            return _user.HasPermission(tenantPermission);
        }
        var permission = parts.FirstOrDefault()?.ToLowerInvariant() switch
        {
            "auth" => "platform.users.view",
            "users" => method == HttpMethods.Get ? "platform.users.view" : "platform.users.manage",
            "countries" or "currencies" or "time-zones" or "languages" or "states" or "cities" or "business-types" or "industry-types" or "business-categories" => method == HttpMethods.Get ? "platform.commonmasters.view" : "platform.commonmasters.manage",
            "settings" => method == HttpMethods.Get ? "platform.settings.view" : "platform.settings.manage",
            "plans" => method == HttpMethods.Get ? "platform.plans.view" : "platform.plans.manage",
            "subscriptions" or "subscription-policies" => method == HttpMethods.Get ? "platform.subscriptions.view" : "platform.subscriptions.manage",
            "usage" => "platform.usage.view",
            "tenant-defaults" => method == HttpMethods.Get ? "platform.settings.view" : "platform.tenantdefaults.manage",
            "billing" => method == HttpMethods.Get ? "platform.billing.view" : "platform.billing.manage",
            "security" or "roles" or "permissions" => method == HttpMethods.Get ? "platform.security.view" : "platform.security.manage",
            "communication" => method == HttpMethods.Get ? "platform.communication.view" : "platform.communication.manage",
            "integrations" or "api-credentials" or "webhooks" => method == HttpMethods.Get ? "platform.integrations.view" : "platform.integrations.manage",
            "audit-logs" => "platform.audit.view",
            "compliance" or "system" => method == HttpMethods.Get ? "platform.operations.view" : "platform.operations.manage",
            "maintenance" => method == HttpMethods.Get ? "platform.maintenance.view" : "platform.maintenance.manage",
            "support" or "announcements" => method == HttpMethods.Get ? "platform.support.view" : "platform.support.manage",
            _ => "platform.admin"
        };
        return _user.HasPermission(permission);
    }

    private async Task<IActionResult> SelectAsync(ResourceRoute route, int page, int pageSize, string? search, string? sortBy, bool sortDescending, bool? isActive, int? countryId, int? stateId)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 100);
        using var db = _connections.CreatePlatformConnection();
        db.Open();

        var where = new List<string>();
        var args = new DynamicParameters();
        if (route.Id is not null) { where.Add($"[{route.Spec.IdColumn}] = @id"); args.Add("id", route.Id); }
        if (route.ParentColumn is not null) { where.Add($"[{route.ParentColumn}] = @parentId"); args.Add("parentId", route.ParentId); }
        if (route.Spec.SoftDeleteColumn is not null)
            where.Add($"[{route.Spec.SoftDeleteColumn}] = {(route.Spec.SoftDeleteColumn == "IsDeleted" ? 0 : 1)}");
        if (route.Spec.Table == "States" && countryId is > 0)
        {
            where.Add("[CountryId] = @countryId");
            args.Add("countryId", countryId);
        }
        if (route.Spec.Table == "Cities" && stateId is > 0)
        {
            where.Add("[StateId] = @stateId");
            args.Add("stateId", stateId);
        }
        if (isActive.HasValue && route.Spec.ReadColumns.Contains("IsActive", StringComparer.OrdinalIgnoreCase))
        {
            where.Add("[IsActive] = @isActive");
            args.Add("isActive", isActive.Value);
        }
        if (route.Spec.Table == "TenantDefaultSettings") where.Add("[ApplyToNewTenants] = 1");
        if (!string.IsNullOrWhiteSpace(search) && route.Spec.SearchColumns.Length > 0)
        {
            where.Add("(" + string.Join(" OR ", route.Spec.SearchColumns.Select(c => $"[{c}] LIKE @search")) + ")");
            args.Add("search", $"%{search.Trim()}%");
        }
        var predicate = where.Count == 0 ? "" : " WHERE " + string.Join(" AND ", where);
        var total = await Dapper.SqlMapper.ExecuteScalarAsync<int>(db, $"SELECT COUNT(1) FROM dbo.[{route.Spec.Table}]{predicate};", args);
        args.Add("offset", (page - 1) * pageSize);
        args.Add("pageSize", pageSize);
        var readColumns = route.Spec.ReadColumns.Select(column =>
        {
            if (column == "SettingValue" && route.Spec.Table is "Settings" or "BillingSettings" or "SupportSettings")
                return "CASE WHEN LOWER(SettingKey) LIKE '%secret%' OR LOWER(SettingKey) LIKE '%token%' OR LOWER(SettingKey) LIKE '%password%' OR LOWER(SettingKey) LIKE '%api_key%' THEN N'********' ELSE SettingValue END AS [SettingValue]";
            return $"[{column}]";
        }).Concat(HasRowVersion(route.Spec.Table) ? ["[RowVersion]"] : Array.Empty<string>()).Distinct(StringComparer.OrdinalIgnoreCase);
        var sortColumn = route.Spec.ReadColumns.FirstOrDefault(column => column.Equals(sortBy, StringComparison.OrdinalIgnoreCase)) ?? route.Spec.IdColumn;
        var direction = sortDescending ? "DESC" : "ASC";
        var rows = await Dapper.SqlMapper.QueryAsync(db,
            $"SELECT {string.Join(",", readColumns)} FROM dbo.[{route.Spec.Table}]{predicate} ORDER BY [{sortColumn}] {direction} OFFSET @offset ROWS FETCH NEXT @pageSize ROWS ONLY;", args);
        var first = rows.FirstOrDefault();
        if (route.Id is not null && first is null) return NotFound(ApiResponse.Fail("Record was not found."));
        object data = route.Id is not null
            ? first!
            : new { Items = rows, TotalCount = total, PageNumber = page, PageSize = pageSize };
        return Ok(ApiResponse<object>.Ok(data));
    }

    private async Task<IActionResult> InsertAsync(ResourceRoute route, JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object) return BadRequest(ApiResponse.Fail("A JSON object is required."));
        var validationError = ValidatePayload(route.Spec.Table, body);
        if (validationError is not null) return BadRequest(ApiResponse.Fail(validationError));
        var values = ReadValues(body, route.Spec.WriteColumns);
        if (route.Spec.Table == "ServiceAnnouncements")
            values["CreatedBy"] = _user.Username;
        if (route.ParentColumn is not null)
        {
            if (values.TryGetValue(route.ParentColumn, out var supplied) && Convert.ToInt32(supplied) != route.ParentId)
                return BadRequest(ApiResponse.Fail("The parent id in the request does not match the route."));
            values[route.ParentColumn] = route.ParentId;
        }
        if (values.Count == 0) return BadRequest(ApiResponse.Fail("No writable fields were supplied."));
        if (route.Spec.Table == "PlatformUsers") return await CreatePlatformUserAsync(values);

        using var db = _connections.CreatePlatformConnection();
        db.Open();
        var insertMasterError = await ValidateMasterReferencesAsync(db, route.Spec.Table, values);
        if (insertMasterError is not null) return BadRequest(ApiResponse.Fail(insertMasterError));
        if (await HasDuplicateMasterCodeAsync(db, route.Spec.Table, values))
            return Conflict(ApiResponse.Fail("A record with this code already exists."));
        if (route.Spec.Table == "BillingInvoices")
        {
            var tenantId = GetInt(body, "TenantId");
            var subscriptionId = GetInt(body, "SubscriptionId");
            var matches = await Dapper.SqlMapper.ExecuteScalarAsync<int>(db, @"
                SELECT COUNT(1) FROM dbo.Subscriptions WHERE SubscriptionId = @subscriptionId AND TenantId = @tenantId AND IsDeleted = 0;",
                new { tenantId, subscriptionId });
            if (matches == 0) return BadRequest(ApiResponse.Fail("The invoice subscription does not belong to the supplied tenant."));
        }
        if (route.Spec.Table == "BillingPayments")
        {
            var tenantId = GetInt(body, "TenantId");
            var invoiceId = GetLong(body, "InvoiceId");
            var matches = await Dapper.SqlMapper.ExecuteScalarAsync<int>(db, @"
                SELECT COUNT(1) FROM dbo.BillingInvoices WHERE InvoiceId = @invoiceId AND TenantId = @tenantId;",
                new { tenantId, invoiceId });
            if (matches == 0) return BadRequest(ApiResponse.Fail("The payment invoice does not belong to the supplied tenant."));
        }
        var columns = values.Keys.Select(c => $"[{c}]").ToArray();
        var parameters = values.Keys.Select((_, i) => $"@p{i}").ToArray();
        var args = new DynamicParameters();
        var index = 0;
        foreach (var value in values.Values) args.Add($"p{index++}", value);
        var id = await Dapper.SqlMapper.ExecuteScalarAsync<long>(db,
            $"INSERT INTO dbo.[{route.Spec.Table}] ({string.Join(",", columns)}) VALUES ({string.Join(",", parameters)}); SELECT CAST(SCOPE_IDENTITY() AS bigint);", args);
        await _audit.WriteAsync(route.Spec.Table, id.ToString(), "Create", _user.Username, route.ParentId);
        return Ok(ApiResponse<object>.Ok(new { Id = id }, "Created."));
    }

    private async Task<IActionResult> UpdateAsync(ResourceRoute route, JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object) return BadRequest(ApiResponse.Fail("A JSON object is required."));
        var validationError = ValidatePayload(route.Spec.Table, body);
        if (validationError is not null) return BadRequest(ApiResponse.Fail(validationError));
        var values = ReadValues(body, route.Spec.WriteColumns);
        if (values.Count == 0) return BadRequest(ApiResponse.Fail("No writable fields were supplied."));
        byte[]? expectedVersion = null;
        if (HasRowVersion(route.Spec.Table))
        {
            var versionValue = GetString(body, "RowVersion");
            try { expectedVersion = Convert.FromBase64String(versionValue ?? string.Empty); }
            catch (FormatException) { return BadRequest(ApiResponse.Fail("A valid RowVersion value is required.")); }
            if (expectedVersion.Length != 8) return BadRequest(ApiResponse.Fail("A valid RowVersion value is required."));
        }
        string? password = null;
        if (route.Spec.Table == "PlatformUsers")
            password = values.Remove("Password", out var rawPassword) ? rawPassword?.ToString() : null;
        using var db = _connections.CreatePlatformConnection();
        db.Open();
        var updateMasterError = await ValidateMasterReferencesAsync(db, route.Spec.Table, values);
        if (updateMasterError is not null) return BadRequest(ApiResponse.Fail(updateMasterError));
        if (route.Spec.Table == "IndustryTypes" && values.TryGetValue("BusinessTypeId", out var newBusinessTypeId))
        {
            var currentBusinessTypeId = await Dapper.SqlMapper.ExecuteScalarAsync<int?>(db,
                "SELECT BusinessTypeId FROM dbo.IndustryTypes WHERE IndustryTypeId = @id;", new { id = route.Id });
            if (currentBusinessTypeId is not null && currentBusinessTypeId != Convert.ToInt32(newBusinessTypeId))
                return Conflict(ApiResponse.Fail("An existing Industry Type cannot be moved to another Business Type. Create a new Industry Type."));
        }
        if (route.Spec.Table == "BusinessCategories")
        {
            var currentParent = await Dapper.SqlMapper.QueryFirstOrDefaultAsync<(int? BusinessTypeId, int? IndustryTypeId)>(db,
                "SELECT BusinessTypeId, IndustryTypeId FROM dbo.BusinessCategories WHERE BusinessCategoryId = @id;", new { id = route.Id });
            if ((currentParent.BusinessTypeId is not null &&
                 currentParent.BusinessTypeId != Convert.ToInt32(values["BusinessTypeId"])) ||
                (currentParent.IndustryTypeId is not null &&
                 currentParent.IndustryTypeId != Convert.ToInt32(values["IndustryTypeId"])))
                return Conflict(ApiResponse.Fail("An existing Business Category cannot be moved to another parent. Create a new category."));
        }
        if (await HasDuplicateMasterCodeAsync(db, route.Spec.Table, values, route.Id))
            return Conflict(ApiResponse.Fail("A record with this code already exists."));
        if (route.Spec.Table == "PlatformUsers" && values.TryGetValue("Role", out var roleValue))
        {
            var roleExists = await Dapper.SqlMapper.ExecuteScalarAsync<int>(db,
                "SELECT COUNT(1) FROM dbo.PlatformRoles WHERE RoleCode = @role AND IsActive = 1;", new { role = roleValue });
            if (roleExists == 0) return BadRequest(ApiResponse.Fail("The requested platform role is not active."));
        }
        var args = new DynamicParameters();
        args.Add("id", route.Id);
        var setters = new List<string>();
        var index = 0;
        foreach (var (column, value) in values)
        {
            setters.Add($"[{column}] = @p{index}");
            args.Add($"p{index++}", value);
        }
        if (!string.IsNullOrWhiteSpace(password))
        {
            setters.Add("[PasswordHash] = @passwordHash");
            args.Add("passwordHash", BCrypt.Net.BCrypt.HashPassword(password));
        }
        if (route.Spec.Table == "PlatformUsers")
        {
            setters.Add("[ModifiedBy] = @actor");
            setters.Add("[ModifiedDate] = SYSUTCDATETIME()");
            args.Add("actor", _user.Username);
        }
        else if (route.Spec.Table is "Tenants" or "Plans" or "Subscriptions" or "States" or "Cities")
        {
            setters.Add("[ModifiedBy] = @actor");
            setters.Add("[ModifiedDate] = SYSUTCDATETIME()");
            args.Add("actor", _user.Username);
        }
        var predicate = $"[{route.Spec.IdColumn}] = @id" + (route.ParentColumn is null ? "" : $" AND [{route.ParentColumn}] = @parentId");
        if (expectedVersion is not null)
        {
            predicate += " AND [RowVersion] = @rowVersion";
            args.Add("rowVersion", expectedVersion);
        }
        if (route.ParentColumn is not null) args.Add("parentId", route.ParentId);
        var count = await Dapper.SqlMapper.ExecuteAsync(db, $"UPDATE dbo.[{route.Spec.Table}] SET {string.Join(",", setters)} WHERE {predicate};", args);
        if (count == 0) return HasRowVersion(route.Spec.Table)
            ? Conflict(ApiResponse.Fail("The record changed since it was loaded. Reload it and try again."))
            : NotFound(ApiResponse.Fail("Record was not found."));
        await _audit.WriteAsync(route.Spec.Table, route.Id.ToString(), "Update", _user.Username, route.ParentId);
        return Ok(ApiResponse.Ok("Updated."));
    }

    private async Task<IActionResult> DeactivateAsync(ResourceRoute route)
    {
        var column = route.Spec.SoftDeleteColumn;
        if (column is null) return Conflict(ApiResponse.Fail("This record has no safe deactivation field."));
        using var db = _connections.CreatePlatformConnection();
        db.Open();
        var predicate = $"[{route.Spec.IdColumn}] = @id" + (route.ParentColumn is null ? "" : $" AND [{route.ParentColumn}] = @parentId");
        var args = new DynamicParameters(new { id = route.Id });
        if (route.ParentColumn is not null) args.Add("parentId", route.ParentId);
        var count = await Dapper.SqlMapper.ExecuteAsync(db, $"UPDATE dbo.[{route.Spec.Table}] SET [{column}] = 0 WHERE {predicate};", args);
        if (count == 0) return NotFound(ApiResponse.Fail("Record was not found."));
        await _audit.WriteAsync(route.Spec.Table, route.Id.ToString(), "Deactivate", _user.Username, route.ParentId);
        return Ok(ApiResponse.Ok("Record deactivated."));
    }

    private async Task<IActionResult> RunActionAsync(string[] parts, string action, JsonElement body = default)
    {
        var baseParts = parts[..^1];
        var route = Resolve(baseParts);
        if (route is null) return NotFound(ApiResponse.Fail("Action target was not found."));
        if (route.Id is null && route.Spec.Table == "MaintenancePolicies")
        {
            using var maintenanceDb = _connections.CreatePlatformConnection();
            maintenanceDb.Open();
            var firstPolicy = await Dapper.SqlMapper.ExecuteScalarAsync<int?>(maintenanceDb,
                "SELECT TOP (1) MaintenancePolicyId FROM dbo.MaintenancePolicies ORDER BY MaintenancePolicyId;");
            if (firstPolicy is not null) route = route with { Id = firstPolicy };
        }
        if (route.Id is null) return NotFound(ApiResponse.Fail("Action target was not found."));
        if (route.Spec.Table == "Subscriptions" && action == "renew")
        {
            using var renewDb = _connections.CreatePlatformConnection();
            renewDb.Open();
            var renewed = await Dapper.SqlMapper.ExecuteAsync(renewDb, @"
                UPDATE dbo.Subscriptions SET EndDate = DATEADD(MONTH, 1,
                    CASE WHEN EndDate > SYSUTCDATETIME() THEN EndDate ELSE SYSUTCDATETIME() END),
                    Status = 'Active', ModifiedBy = @actor, ModifiedDate = SYSUTCDATETIME()
                WHERE SubscriptionId = @id AND IsDeleted = 0;", new { id = route.Id, actor = _user.Username });
            if (renewed == 0) return NotFound(ApiResponse.Fail("Subscription was not found."));
            await _audit.WriteAsync("Subscriptions", route.Id.ToString(), "Renew", _user.Username);
            return Ok(ApiResponse.Ok("Subscription renewed for one month."));
        }
        if (route.Spec.Table == "Subscriptions" && action is "upgrade" or "downgrade")
        {
            var targetPlanId = GetInt(body, "PlanId");
            if (targetPlanId is null) return BadRequest(ApiResponse.Fail("PlanId is required for an upgrade or downgrade."));
            using var changeDb = _connections.CreatePlatformConnection();
            changeDb.Open();
            var planSnapshot = await Dapper.SqlMapper.QueryFirstOrDefaultAsync<PlanSnapshot>(changeDb,
                "SELECT MonthlyPrice, CurrencyCode FROM dbo.Plans WHERE PlanId = @targetPlanId AND IsActive = 1 AND IsDeleted = 0;", new { targetPlanId });
            var subscription = await Dapper.SqlMapper.QueryFirstOrDefaultAsync<string>(changeDb, @"
                SELECT p.CurrencyCode
                FROM dbo.Subscriptions s
                INNER JOIN dbo.Plans p ON p.PlanId = s.PlanId
                WHERE s.SubscriptionId = @id AND s.IsDeleted = 0;", new { id = route.Id });
            if (planSnapshot is null || subscription is null) return BadRequest(ApiResponse.Fail("The target plan or subscription is unavailable."));
            var planPrice = planSnapshot.MonthlyPrice;
            // Amounts in different currencies are never comparable; block a
            // change that would silently reprice the subscription in another
            // currency instead of comparing raw amounts.
            if (!string.Equals(planSnapshot.CurrencyCode, subscription, StringComparison.OrdinalIgnoreCase))
                return BadRequest(ApiResponse.Fail($"The target plan is priced in {planSnapshot.CurrencyCode}; the current plan is priced in {subscription}. Repricing across currencies is not supported."));
            var currentPrice = (await Dapper.SqlMapper.QueryFirstOrDefaultAsync<decimal>(changeDb,
                "SELECT Amount FROM dbo.Subscriptions WHERE SubscriptionId = @id AND IsDeleted = 0;", new { id = route.Id }));
            if (action == "upgrade" && planPrice <= currentPrice || action == "downgrade" && planPrice >= currentPrice)
                return BadRequest(ApiResponse.Fail("The target plan price does not match the requested change."));
            var changed = await Dapper.SqlMapper.ExecuteAsync(changeDb, @"
                UPDATE dbo.Subscriptions SET PlanId = @targetPlanId, Amount = @planPrice,
                    ModifiedBy = @actor, ModifiedDate = SYSUTCDATETIME()
                WHERE SubscriptionId = @id AND IsDeleted = 0;", new { targetPlanId, planPrice, actor = _user.Username, id = route.Id });
            if (changed == 0) return NotFound(ApiResponse.Fail("Subscription was not found."));
            await _audit.WriteAsync("Subscriptions", route.Id.ToString(), action, _user.Username);
            return Ok(ApiResponse.Ok($"Subscription {action} completed."));
        }
        byte[]? expectedVersion = null;
        if (HasRowVersion(route.Spec.Table))
        {
            var versionValue = GetString(body, "RowVersion");
            try { expectedVersion = Convert.FromBase64String(versionValue ?? string.Empty); }
            catch (FormatException) { return BadRequest(ApiResponse.Fail("A valid RowVersion value is required.")); }
            if (expectedVersion.Length != 8) return BadRequest(ApiResponse.Fail("A valid RowVersion value is required."));
        }
        (string Column, object? Value) transition = action switch
        {
            "activate" => route.Spec.Table == "Tenants" ? ("Status", (object)"Active") : ("IsActive", true),
            "deactivate" or "suspend" => (route.Spec.Table == "Tenants" ? "Status" : "IsActive", route.Spec.Table == "Tenants" ? "Suspended" : false),
            "publish" => ("Status", "Published"),
            "archive" or "cancel" => ("Status", action == "cancel" ? "Cancelled" : "Archived"),
            "enable" => ("IsEnabled", true),
            "disable" => ("IsEnabled", false),
            "revoke" => (route.Spec.Table == "RefreshTokens" ? "IsRevoked" : "RevokedAt", route.Spec.Table == "RefreshTokens" ? true : (object)DateTime.UtcNow),
            _ => (string.Empty, null)
        };
        var (column, value) = transition;
        if (string.IsNullOrEmpty(column)) return Conflict(ApiResponse.Fail($"Action '{action}' is not configured."));
        using var db = _connections.CreatePlatformConnection();
        db.Open();
        if (route.Spec.Table == "RefreshTokens" && action == "revoke")
        {
            var revoked = await Dapper.SqlMapper.ExecuteAsync(db, @"
                UPDATE dbo.RefreshTokens SET IsRevoked = 1, RevokedDate = SYSUTCDATETIME() WHERE RefreshTokenId = @id;", new { id = route.Id });
            if (revoked == 0) return NotFound(ApiResponse.Fail("Session was not found."));
            await _audit.WriteAsync("RefreshTokens", route.Id.ToString(), "Revoke", _user.Username);
            return Ok(ApiResponse.Ok("Session revoked."));
        }
        var sqlValue = value is DateTime ? "SYSUTCDATETIME()" : "@value";
        var args = new DynamicParameters(new { id = route.Id, value });
        var predicate = $"[{route.Spec.IdColumn}] = @id";
        if (expectedVersion is not null)
        {
            predicate += " AND [RowVersion] = @rowVersion";
            args.Add("rowVersion", expectedVersion);
        }
        var count = await Dapper.SqlMapper.ExecuteAsync(db,
            $"UPDATE dbo.[{route.Spec.Table}] SET [{column}] = {sqlValue} WHERE {predicate};", args);
        if (count == 0) return HasRowVersion(route.Spec.Table)
            ? Conflict(ApiResponse.Fail("The record changed since it was loaded. Reload it and try again."))
            : NotFound(ApiResponse.Fail("Action target was not found."));
        await _audit.WriteAsync(route.Spec.Table, route.Id.ToString(), action, _user.Username);
        return Ok(ApiResponse.Ok($"{action} completed."));
    }

    private async Task<IActionResult> CreateCredentialAsync(JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object) return BadRequest(ApiResponse.Fail("A JSON object is required."));
        var name = GetString(body, "CredentialName");
        if (string.IsNullOrWhiteSpace(name)) return BadRequest(ApiResponse.Fail("CredentialName is required."));
        var secret = "oneerp_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret))).ToLowerInvariant();
        var tenantId = GetInt(body, "TenantId");
        using var db = _connections.CreatePlatformConnection();
        db.Open();
        var id = await Dapper.SqlMapper.ExecuteScalarAsync<long>(db, @"
            INSERT dbo.ApiCredentials(TenantId, CredentialName, KeyPrefix, SecretHash, ScopesJson, ExpiresAt, CreatedAt, CreatedBy)
            VALUES (@TenantId, @CredentialName, @KeyPrefix, @SecretHash, @ScopesJson, @ExpiresAt, SYSUTCDATETIME(), @CreatedBy);
            SELECT CAST(SCOPE_IDENTITY() AS bigint);", new
        {
            TenantId = tenantId,
            CredentialName = name.Trim(),
            KeyPrefix = secret[..15],
            SecretHash = hash,
            ScopesJson = GetString(body, "ScopesJson") ?? "[]",
            ExpiresAt = GetDate(body, "ExpiresAt"),
            CreatedBy = _user.Username
        });
        await _audit.WriteAsync("ApiCredentials", id.ToString(), "Create", _user.Username, tenantId);
        return Ok(ApiResponse<object>.Ok(new { ApiCredentialId = id, Secret = secret }, "Save this secret now; it is shown only once."));
    }

    private async Task<IActionResult> CreatePlatformUserAsync(Dictionary<string, object?> values)
    {
        var password = values.Remove("Password", out var supplied) ? supplied?.ToString() : null;
        if (string.IsNullOrWhiteSpace(password) || password.Length < 12 || password.Length > 128)
            return BadRequest(ApiResponse.Fail("Password must be between 12 and 128 characters."));
        if (!values.TryGetValue("Username", out var username) || string.IsNullOrWhiteSpace(username?.ToString()))
            return BadRequest(ApiResponse.Fail("Username is required."));
        if (username.ToString()!.Length > 100) return BadRequest(ApiResponse.Fail("Username must be at most 100 characters."));
        if (!values.TryGetValue("FullName", out var fullName) || string.IsNullOrWhiteSpace(fullName?.ToString()) || fullName.ToString()!.Length > 200)
            return BadRequest(ApiResponse.Fail("FullName is required and must be at most 200 characters."));
        if (!values.TryGetValue("Role", out var suppliedRole) || string.IsNullOrWhiteSpace(suppliedRole?.ToString()))
            return BadRequest(ApiResponse.Fail("Role is required."));
        if (suppliedRole.ToString()!.Length > 50) return BadRequest(ApiResponse.Fail("Role must be at most 50 characters."));
        using (var roleDb = _connections.CreatePlatformConnection())
        {
            roleDb.Open();
            var roleExists = await Dapper.SqlMapper.ExecuteScalarAsync<int>(roleDb,
                "SELECT COUNT(1) FROM dbo.PlatformRoles WHERE RoleCode = @role AND IsActive = 1;", new { role = suppliedRole });
            if (roleExists == 0) return BadRequest(ApiResponse.Fail("The requested platform role is not active."));
        }
        values["PasswordHash"] = BCrypt.Net.BCrypt.HashPassword(password);
        values.Remove("CreatedBy");
        values.Remove("ModifiedBy");
        values["CreatedBy"] = _user.Username;
        values["ModifiedBy"] = _user.Username;
        using var db = _connections.CreatePlatformConnection();
        db.Open();
        var columns = values.Keys.Select(c => $"[{c}]").ToArray();
        var args = new DynamicParameters();
        var parameters = new List<string>();
        var index = 0;
        foreach (var value in values.Values) { parameters.Add($"@p{index}"); args.Add($"p{index++}", value); }
        var id = await Dapper.SqlMapper.ExecuteScalarAsync<int>(db,
            $"INSERT dbo.PlatformUsers({string.Join(",", columns)}) VALUES ({string.Join(",", parameters)}); SELECT CAST(SCOPE_IDENTITY() AS int);", args);
        await _audit.WriteAsync("PlatformUsers", id.ToString(), "Create", _user.Username);
        return Ok(ApiResponse<object>.Ok(new { PlatformUserId = id }, "User created."));
    }

    private async Task<IActionResult> UpsertSettingsAsync(JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Array) return BadRequest(ApiResponse.Fail("Settings must be a JSON array of key/value objects."));
        using var db = _connections.CreatePlatformConnection();
        db.Open();
        using var tx = db.BeginTransaction();
        foreach (var item in body.EnumerateArray())
        {
            var key = GetString(item, "SettingKey");
            if (string.IsNullOrWhiteSpace(key)) return BadRequest(ApiResponse.Fail("Each setting requires SettingKey."));
            if (new[] { "secret", "password", "token", "credential", "private", "signing", "api_key" }
                .Any(sensitive => key.Contains(sensitive, StringComparison.OrdinalIgnoreCase)))
                return BadRequest(ApiResponse.Fail("Secret and password settings cannot be updated through this endpoint."));
            await Dapper.SqlMapper.ExecuteAsync(db, @"
                IF EXISTS (SELECT 1 FROM dbo.Settings WHERE SettingKey = @SettingKey)
                    UPDATE dbo.Settings SET SettingValue = @SettingValue, [Description] = @Description, UpdatedBy = @Actor, UpdatedDate = SYSUTCDATETIME() WHERE SettingKey = @SettingKey;
                ELSE INSERT dbo.Settings(SettingKey, SettingValue, [Description], UpdatedBy, UpdatedDate) VALUES(@SettingKey, @SettingValue, @Description, @Actor, SYSUTCDATETIME());",
                new { SettingKey = key, SettingValue = GetString(item, "SettingValue"), Description = GetString(item, "Description"), Actor = _user.Username }, tx);
        }
        tx.Commit();
        await _audit.WriteAsync("Settings", null, "Update", _user.Username);
        return Ok(ApiResponse.Ok("Settings updated."));
    }

    private async Task<IActionResult> UpsertSingletonAsync(string path, JsonElement body)
    {
        var route = Resolve(Parts(path));
        if (route is null) return NotFound(ApiResponse.Fail("Unknown singleton resource."));
        using var db = _connections.CreatePlatformConnection();
        db.Open();
        var first = await Dapper.SqlMapper.QueryFirstOrDefaultAsync(db,
            $"SELECT TOP (1) [{route.Spec.IdColumn}] AS Id FROM dbo.[{route.Spec.Table}] ORDER BY [{route.Spec.IdColumn}];");
        var id = (long?)first?.Id;
        if (id is null)
        {
            var created = await InsertAsync(route, body);
            return created;
        }
        return await UpdateAsync(route with { Id = id }, body);
    }

    private async Task<IActionResult> ReplacePlanFeaturesAsync(int planId, JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Array) return BadRequest(ApiResponse.Fail("Features must be a JSON array."));
        using var db = _connections.CreatePlatformConnection();
        db.Open();
        using var tx = db.BeginTransaction();
        await Dapper.SqlMapper.ExecuteAsync(db, "DELETE FROM dbo.PlanFeatures WHERE PlanId = @planId;", new { planId }, tx);
        foreach (var item in body.EnumerateArray())
        {
            var code = GetString(item, "FeatureCode");
            var name = GetString(item, "FeatureName");
            if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name))
                return BadRequest(ApiResponse.Fail("Each feature needs FeatureCode and FeatureName."));
            await Dapper.SqlMapper.ExecuteAsync(db, @"INSERT dbo.PlanFeatures(PlanId, FeatureCode, FeatureName, IsEnabled, LimitValue, CreatedAt, ModifiedAt)
                VALUES(@planId,@code,@name,@enabled,@limit,SYSUTCDATETIME(),SYSUTCDATETIME());",
                new { planId, code, name, enabled = GetBool(item, "IsEnabled") ?? true, limit = GetLong(item, "LimitValue") }, tx);
        }
        tx.Commit();
        await _audit.WriteAsync("PlanFeatures", planId.ToString(), "Replace", _user.Username);
        return Ok(ApiResponse.Ok("Plan features replaced."));
    }

    private async Task<IActionResult> ReplaceTenantEntitlementsAsync(int tenantId, JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Array) return BadRequest(ApiResponse.Fail("Entitlements must be a JSON array."));
        using var db = _connections.CreatePlatformConnection();
        db.Open();
        using var tx = db.BeginTransaction();
        await Dapper.SqlMapper.ExecuteAsync(db, "DELETE FROM dbo.TenantEntitlements WHERE TenantId = @tenantId;", new { tenantId }, tx);
        foreach (var item in body.EnumerateArray())
        {
            var code = GetString(item, "FeatureCode");
            if (string.IsNullOrWhiteSpace(code)) return BadRequest(ApiResponse.Fail("Each entitlement needs FeatureCode."));
            await Dapper.SqlMapper.ExecuteAsync(db, @"INSERT dbo.TenantEntitlements(TenantId, FeatureCode, IsEnabled, LimitValue, EffectiveFrom, EffectiveTo, CreatedAt, ModifiedAt)
                VALUES(@tenantId,@code,@enabled,@limit,@from,@to,SYSUTCDATETIME(),SYSUTCDATETIME());",
                new { tenantId, code, enabled = GetBool(item, "IsEnabled") ?? true, limit = GetLong(item, "LimitValue"), from = GetDate(item, "EffectiveFrom") ?? DateTime.UtcNow, to = GetDate(item, "EffectiveTo") }, tx);
        }
        tx.Commit();
        await _audit.WriteAsync("TenantEntitlements", tenantId.ToString(), "Replace", _user.Username, tenantId);
        return Ok(ApiResponse.Ok("Tenant entitlements replaced."));
    }

    private async Task<IActionResult> TenantLimitsAsync(int tenantId)
    {
        using var db = _connections.CreatePlatformConnection();
        db.Open();
        var rows = await Dapper.SqlMapper.QueryAsync(db, @"
            SELECT FeatureCode, IsEnabled, LimitValue, EffectiveFrom, EffectiveTo
            FROM dbo.TenantEntitlements WHERE TenantId = @tenantId
              AND EffectiveFrom <= SYSUTCDATETIME() AND (EffectiveTo IS NULL OR EffectiveTo > SYSUTCDATETIME())
            ORDER BY FeatureCode;", new { tenantId });
        return Ok(ApiResponse<object>.Ok(rows));
    }

    private async Task<IActionResult> UsageSummaryAsync(int? tenantId)
    {
        using var db = _connections.CreatePlatformConnection();
        db.Open();
        var summary = await Dapper.SqlMapper.QueryAsync(db, @"
            SELECT TenantId, MetricCode, SUM(Quantity) AS Quantity,
                   MIN(PeriodStart) AS PeriodStart, MAX(PeriodEnd) AS PeriodEnd,
                   MAX(RecordedAt) AS LastRecordedAt
            FROM dbo.UsageRecords
            WHERE @tenantId IS NULL OR TenantId = @tenantId
            GROUP BY TenantId, MetricCode
            ORDER BY TenantId, MetricCode;", new { tenantId });
        return Ok(ApiResponse<object>.Ok(summary));
    }

    private async Task<IActionResult> PreloadDefaultsAsync(int tenantId)
    {
        using var db = _connections.CreatePlatformConnection();
        db.Open();
        var defaults = await Dapper.SqlMapper.QueryAsync(db, @"
            SELECT DefaultSettingId, Category, SettingKey, DefaultValue, DataType, Description
            FROM dbo.TenantDefaultSettings WHERE ApplyToNewTenants = 1 AND IsActive = 1 ORDER BY Category, SettingKey;");
        var entries = defaults.Select(item => new { item.SettingKey, item.DefaultValue, item.Description }).ToArray();
        if (entries.Any(item => item.SettingKey.Length > 100 || (item.DefaultValue?.Length ?? 0) > 500 || (item.Description?.Length ?? 0) > 500))
            return Conflict(ApiResponse.Fail("A default exceeds the tenant ApplicationSettings column limits."));
        var resolved = await _tenantDatabaseResolver.ResolveAsync(tenantId, HttpContext.RequestAborted);
        await using (resolved.Connection)
        {
            using var transaction = await resolved.Connection.BeginTransactionAsync(HttpContext.RequestAborted);
            foreach (var entry in entries)
            {
                await Dapper.SqlMapper.ExecuteAsync(resolved.Connection, @"
                    IF EXISTS (SELECT 1 FROM dbo.ApplicationSettings WHERE SettingKey = @SettingKey)
                        UPDATE dbo.ApplicationSettings SET SettingValue = @DefaultValue, [Description] = @Description, UpdatedBy = @Actor, UpdatedDate = SYSUTCDATETIME() WHERE SettingKey = @SettingKey;
                    ELSE INSERT dbo.ApplicationSettings(SettingKey, SettingValue, [Description], UpdatedBy, UpdatedDate) VALUES(@SettingKey, @DefaultValue, @Description, @Actor, SYSUTCDATETIME());",
                    new { entry.SettingKey, entry.DefaultValue, entry.Description, Actor = _user.Username }, transaction);
            }
            await transaction.CommitAsync(HttpContext.RequestAborted);
        }
        await _audit.WriteAsync("TenantDefaultSettings", tenantId.ToString(), "Preload", _user.Username, tenantId);
        return Ok(ApiResponse<object>.Ok(new { TenantId = tenantId, Applied = entries.Length }, "Defaults applied."));
    }

    private async Task<IActionResult> TenantConnectionStatusAsync(int tenantId)
    {
        try
        {
            var resolved = await _tenantDatabaseResolver.ResolveAsync(tenantId, HttpContext.RequestAborted);
            await using (resolved.Connection)
            {
                var result = await Dapper.SqlMapper.QuerySingleAsync<int>(resolved.Connection, "SELECT 1;");
                return Ok(ApiResponse<object>.Ok(new { TenantId = tenantId, IsConnected = result == 1, DatabaseName = resolved.DatabaseName }));
            }
        }
        catch
        {
            return Ok(ApiResponse<object>.Ok(new { TenantId = tenantId, IsConnected = false }));
        }
    }

    private async Task<IActionResult> PreviewTemplateAsync(int templateId, JsonElement body)
    {
        using var db = _connections.CreatePlatformConnection();
        db.Open();
        var template = await Dapper.SqlMapper.QueryFirstOrDefaultAsync(db, @"
            SELECT TemplateCode, Subject, Body FROM dbo.NotificationTemplates WHERE TemplateId = @templateId;", new { templateId });
        if (template is null) return NotFound(ApiResponse.Fail("Notification template was not found."));
        var subject = (string?)template.Subject ?? string.Empty;
        var content = (string?)template.Body ?? string.Empty;
        if (TryProperty(body, "Tokens", out var tokens) && tokens.ValueKind == JsonValueKind.Object)
        {
            foreach (var token in tokens.EnumerateObject())
            {
                var value = token.Value.ValueKind == JsonValueKind.String ? token.Value.GetString() : token.Value.GetRawText();
                var placeholder = "{{" + token.Name + "}}";
                subject = subject.Replace(placeholder, value ?? string.Empty, StringComparison.OrdinalIgnoreCase);
                content = content.Replace(placeholder, value ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            }
        }
        return Ok(ApiResponse<object>.Ok(new { template.TemplateCode, Subject = subject, Body = content }));
    }

    private async Task<IActionResult> ProvisionTenantAsync(int tenantId)
    {
        var tenant = await _tenantService.ProvisionAsync(tenantId, _user.Username);
        return Ok(ApiResponse<object>.Ok(new { tenant.TenantId, tenant.DatabaseName, tenant.DatabaseProvisioned }, "Tenant database provisioned."));
    }

    private async Task<IActionResult> HealthAsync()
    {
        using var db = _connections.CreatePlatformConnection();
        db.Open();
        var result = await Dapper.SqlMapper.QuerySingleAsync(db, "SELECT DB_NAME() AS DatabaseName, SYSUTCDATETIME() AS CheckedAt, CAST(1 AS bit) AS Healthy;");
        return Ok(ApiResponse<object>.Ok(result));
    }

    private async Task<IActionResult> GetPlatformRolesAsync()
    {
        using var db = _connections.CreatePlatformConnection();
        db.Open();
        var roles = await Dapper.SqlMapper.QueryAsync(db, @"
            SELECT RoleId, RoleCode, RoleName, Description, IsSystem, PermissionsOverridden, IsActive, RowVersion
            FROM dbo.PlatformRoles ORDER BY RoleName, RoleCode;");
        return Ok(ApiResponse<object>.Ok(roles));
    }

    private async Task<IActionResult> GetPlatformPermissionsAsync()
    {
        using var db = _connections.CreatePlatformConnection();
        db.Open();
        var permissions = await Dapper.SqlMapper.QueryAsync(db, @"
            SELECT PermissionId, PermissionCode, PermissionName, Description, IsActive, RowVersion
            FROM dbo.PlatformPermissions ORDER BY PermissionCode;");
        return Ok(ApiResponse<object>.Ok(permissions));
    }

    private async Task<IActionResult> GetRolePermissionsAsync(int roleId)
    {
        using var db = _connections.CreatePlatformConnection();
        db.Open();
        var role = await Dapper.SqlMapper.QueryFirstOrDefaultAsync(db, @"
            SELECT r.RoleId, r.RoleCode, r.RoleName, r.RowVersion,
                   p.PermissionId, p.PermissionCode, p.PermissionName
            FROM dbo.PlatformRoles r
            LEFT JOIN dbo.PlatformRolePermissions rp ON rp.RoleId = r.RoleId
            LEFT JOIN dbo.PlatformPermissions p ON p.PermissionId = rp.PermissionId AND p.IsActive = 1
            WHERE r.RoleId = @roleId ORDER BY p.PermissionCode;", new { roleId });
        if (role is null) return NotFound(ApiResponse.Fail("Platform role was not found."));
        var rows = await Dapper.SqlMapper.QueryAsync(db, @"
            SELECT p.PermissionId, p.PermissionCode, p.PermissionName
            FROM dbo.PlatformRolePermissions rp JOIN dbo.PlatformPermissions p ON p.PermissionId = rp.PermissionId
            WHERE rp.RoleId = @roleId AND p.IsActive = 1 ORDER BY p.PermissionCode;", new { roleId });
        return Ok(ApiResponse<object>.Ok(new { RoleId = role.RoleId, RoleCode = role.RoleCode, RoleName = role.RoleName, RowVersion = role.RowVersion, Permissions = rows }));
    }

    private async Task<IActionResult> ReplaceRolePermissionsAsync(int roleId, JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object || !TryProperty(body, "PermissionCodes", out var codesElement) || codesElement.ValueKind != JsonValueKind.Array)
            return BadRequest(ApiResponse.Fail("PermissionCodes must be a JSON array."));
        if (!TryProperty(body, "RowVersion", out var versionElement) || versionElement.ValueKind != JsonValueKind.String)
            return BadRequest(ApiResponse.Fail("A RowVersion value is required."));
        byte[] version;
        try { version = Convert.FromBase64String(versionElement.GetString() ?? string.Empty); }
        catch (FormatException) { return BadRequest(ApiResponse.Fail("A valid RowVersion value is required.")); }
        if (version.Length != 8) return BadRequest(ApiResponse.Fail("A valid RowVersion value is required."));
        var codes = codesElement.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        using var db = _connections.CreatePlatformConnection();
        db.Open();
        using var transaction = db.BeginTransaction();
        var changed = await Dapper.SqlMapper.ExecuteAsync(db, @"
            UPDATE dbo.PlatformRoles SET ModifiedAt = SYSUTCDATETIME(), PermissionsOverridden = 1
            WHERE RoleId = @roleId AND RowVersion = @version AND IsSystem = 0;", new { roleId, version }, transaction);
        if (changed == 0) return Conflict(ApiResponse.Fail("The role is missing, protected, or changed since it was loaded."));
        var known = (await Dapper.SqlMapper.QueryAsync<string>(db, @"
            SELECT PermissionCode FROM dbo.PlatformPermissions WHERE IsActive = 1 AND PermissionCode IN @codes;", new { codes }, transaction)).ToArray();
        if (known.Length != codes.Length) return BadRequest(ApiResponse.Fail("One or more permission codes are unknown or inactive."));
        await Dapper.SqlMapper.ExecuteAsync(db, "DELETE FROM dbo.PlatformRolePermissions WHERE RoleId = @roleId;", new { roleId }, transaction);
        await Dapper.SqlMapper.ExecuteAsync(db, @"
            INSERT dbo.PlatformRolePermissions(RoleId, PermissionId)
            SELECT @roleId, PermissionId FROM dbo.PlatformPermissions WHERE IsActive = 1 AND PermissionCode IN @codes;", new { roleId, codes }, transaction);
        transaction.Commit();
        var roleName = await Dapper.SqlMapper.ExecuteScalarAsync<string>(db, "SELECT RoleCode FROM dbo.PlatformRoles WHERE RoleId = @roleId;", new { roleId });
        await _audit.WriteAsync("PlatformRoles", roleId.ToString(), "PermissionsUpdated", _user.Username, newValues: JsonSerializer.Serialize(codes));
        return Ok(ApiResponse<object>.Ok(new { RoleId = roleId, RoleCode = roleName, PermissionCodes = codes }, "Role permissions updated."));
    }

    private static bool IsAction(string value) => value is "activate" or "deactivate" or "suspend" or "publish" or "archive" or "renew" or "cancel" or "upgrade" or "downgrade" or "enable" or "disable" or "revoke" or "retry";

    private static bool IsCreateRoute(string[] parts)
    {
        var path = string.Join('/', parts);
        return path is "users" or "countries" or "currencies" or "time-zones" or "languages" or "states" or "cities" or "business-types" or "industry-types" or "business-categories" or "tenant-defaults" or "billing/invoices" or "billing/providers"
            or "communication/providers" or "communication/templates" or "integrations/providers"
            or "webhooks" or "maintenance/windows" or "announcements";
    }

    private static bool IsUpdateRoute(string[] parts)
    {
        if (parts.Length < 2 || !int.TryParse(parts[^1], out _)) return false;
        var path = string.Join('/', parts[..^1]);
        return path is "users" or "countries" or "currencies" or "time-zones" or "languages" or "states" or "cities" or "business-types" or "industry-types" or "business-categories" or "tenant-defaults" or "billing/providers" or "communication/providers"
            or "communication/templates" or "integrations/providers" or "webhooks" or "announcements";
    }

    private string PlatformRelativePath()
    {
        const string prefix = "/api/platform";
        var requestPath = Request.Path.Value ?? string.Empty;
        return requestPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? requestPath[prefix.Length..].Trim('/')
            : string.Empty;
    }

    private static bool HasRowVersion(string table) => table is "PlanFeatures" or "SubscriptionPolicies" or "TenantEntitlements" or "TenantDefaultSettings" or "BillingSettings" or "BillingInvoices" or "BillingPayments" or "PaymentProviders" or "PlatformSecurityPolicies" or "CommunicationProviders" or "NotificationTemplates" or "IntegrationProviders" or "ApiCredentials" or "Webhooks" or "CompliancePolicies" or "BackupPolicies" or "MaintenancePolicies" or "MaintenanceWindows" or "SupportSettings" or "ServiceAnnouncements";

    private static ResourceRoute? Resolve(string[] p)
    {
        if (p.Length == 0) return Spec("Settings");
        if (p[0] == "users" && (p.Length == 1 || p.Length == 2)) return Spec("PlatformUsers", p.Length == 2 ? ParseId(p[1]) : null);
        if (p[0] == "countries" && p.Length <= 2) return Spec("Countries", p.Length == 2 ? ParseId(p[1]) : null);
        if (p[0] == "currencies" && p.Length <= 2) return Spec("Currencies", p.Length == 2 ? ParseId(p[1]) : null);
        if (p[0] == "time-zones" && p.Length <= 2) return Spec("TimeZones", p.Length == 2 ? ParseId(p[1]) : null);
        if (p[0] == "languages" && p.Length <= 2) return Spec("Languages", p.Length == 2 ? ParseId(p[1]) : null);
        if (p[0] == "states" && p.Length <= 2) return Spec("States", p.Length == 2 ? ParseId(p[1]) : null);
        if (p[0] == "cities" && p.Length <= 2) return Spec("Cities", p.Length == 2 ? ParseId(p[1]) : null);
        if (p[0] == "business-types" && p.Length <= 2) return Spec("BusinessTypes", p.Length == 2 ? ParseId(p[1]) : null);
        if (p[0] == "industry-types" && p.Length <= 2) return Spec("IndustryTypes", p.Length == 2 ? ParseId(p[1]) : null);
        if (p[0] == "business-categories" && p.Length <= 2) return Spec("BusinessCategories", p.Length == 2 ? ParseId(p[1]) : null);
        if (p[0] == "settings" && p.Length == 1) return Spec("Settings");
        if (p[0] == "tenants" && p.Length >= 3 && int.TryParse(p[1], out var tenant))
        {
            var table = p[2] switch
            {
                "entitlements" => "TenantEntitlements", "usage" => "UsageRecords", "provisioning-history" => "TenantProvisioningHistory",
                "connection-status" => "TenantConnections", "preload-preview" => "TenantDefaultSettings", _ => null
            };
            if (table is not null)
                return p[2] == "preload-preview"
                    ? Spec(table)
                    : Spec(table, p.Length > 3 ? ParseId(p[3]) : null, "TenantId", tenant);
        }
        if (p[0] == "plans" && p.Length >= 3 && int.TryParse(p[1], out var plan) && p[2] == "features")
            return Spec("PlanFeatures", p.Length > 3 ? ParseId(p[3]) : null, "PlanId", plan);

        long id = 0;
        var hasId = p.Length > 1 && long.TryParse(p[^1], out id);
        var routeKey = hasId ? string.Join('/', p[..^1]) : string.Join('/', p);
        var spec = routeKey switch
        {
            "tenant-defaults" => "TenantDefaultSettings", "subscription-policies" => "SubscriptionPolicies",
            "billing/settings" => "BillingSettings", "billing/invoices" => "BillingInvoices", "billing/payments" => "BillingPayments", "billing/providers" => "PaymentProviders",
            "security/policies" => "PlatformSecurityPolicies", "security/sessions" => "RefreshTokens",
            "communication/providers" => "CommunicationProviders", "communication/templates" => "NotificationTemplates",
            "integrations/providers" => "IntegrationProviders", "api-credentials" => "ApiCredentials", "webhooks" => "Webhooks",
            "audit-logs" => "AuditLogs", "compliance/policies" => "CompliancePolicies", "system/migrations" => "Migrations",
            "system/backups/policies" => "BackupPolicies", "maintenance" => "MaintenancePolicies", "maintenance/windows" => "MaintenanceWindows",
            "maintenance/history" => "MaintenanceHistory", "support/settings" => "SupportSettings", "announcements" => "ServiceAnnouncements",
            "usage" => "UsageRecords", "subscriptions" => "Subscriptions", "tenants" => "Tenants", "plans" => "Plans", _ => null
        };
        return spec is null ? null : Spec(spec, hasId ? id : null);
    }

    private static long? ParseId(string part) => long.TryParse(part, out var value) ? value : null;

    private static ResourceRoute Spec(string table, long? id = null, string? parentColumn = null, int? parentId = null)
    {
        var spec = table switch
        {
            "Settings" => new ResourceSpec(table, "SettingId", ["SettingId", "SettingKey", "SettingValue", "Description", "UpdatedBy", "UpdatedDate"], ["SettingKey", "SettingValue", "Description", "UpdatedBy"], null, ["SettingKey"]),
            "PlatformUsers" => new ResourceSpec(table, "PlatformUserId", ["PlatformUserId", "Username", "Email", "FullName", "Role", "IsActive", "LastLoginDate", "CreatedDate", "ModifiedDate"], ["Username", "Email", "FullName", "Role", "IsActive", "Password"], "IsDeleted", ["Username", "Email", "FullName"]),
            "Countries" => new ResourceSpec(table, "CountryId", ["CountryId", "CountryCode", "CountryName", "PhoneCode", "IsActive", "CreatedAt"], ["CountryCode", "CountryName", "PhoneCode", "IsActive"], null, ["CountryCode", "CountryName", "PhoneCode"]),
            "Currencies" => new ResourceSpec(table, "CurrencyId", ["CurrencyId", "CurrencyCode", "CurrencyName", "CurrencySymbol", "DecimalPlaces", "IsActive", "CreatedAt"], ["CurrencyCode", "CurrencyName", "CurrencySymbol", "DecimalPlaces", "IsActive"], null, ["CurrencyCode", "CurrencyName", "CurrencySymbol"]),
            "TimeZones" => new ResourceSpec(table, "TimeZoneId", ["TimeZoneId", "TimeZoneCode", "TimeZoneName", "UtcOffset", "IsActive", "CreatedAt"], ["TimeZoneCode", "TimeZoneName", "UtcOffset", "IsActive"], null, ["TimeZoneCode", "TimeZoneName"]),
            "Languages" => new ResourceSpec(table, "LanguageId", ["LanguageId", "LanguageCode", "LanguageName", "NativeName", "IsRightToLeft", "IsActive", "CreatedAt"], ["LanguageCode", "LanguageName", "NativeName", "IsRightToLeft", "IsActive"], null, ["LanguageCode", "LanguageName", "NativeName"]),
            "States" => new ResourceSpec(table, "StateId", ["StateId", "CountryId", "Name", "StateCode", "GSTStateCode", "IsActive", "CreatedBy", "CreatedDate", "ModifiedBy", "ModifiedDate"], ["CountryId", "Name", "StateCode", "GSTStateCode", "IsActive"], "IsDeleted", ["Name", "StateCode"]),
            "Cities" => new ResourceSpec(table, "CityId", ["CityId", "CountryId", "StateId", "Name", "PostalCode", "Latitude", "Longitude", "IsActive", "CreatedBy", "CreatedDate", "ModifiedBy", "ModifiedDate"], ["StateId", "Name", "PostalCode", "Latitude", "Longitude", "IsActive"], "IsDeleted", ["Name", "PostalCode"]),
            "BusinessTypes" => new ResourceSpec(table, "BusinessTypeId", ["BusinessTypeId", "Name", "Description", "SortOrder", "IsActive"], ["Name", "Description", "SortOrder", "IsActive"], "IsDeleted", ["Name"]),
            "IndustryTypes" => new ResourceSpec(table, "IndustryTypeId", ["IndustryTypeId", "BusinessTypeId", "Name", "Description", "SortOrder", "IsActive"], ["BusinessTypeId", "Name", "Description", "SortOrder", "IsActive"], "IsDeleted", ["Name"]),
            "BusinessCategories" => new ResourceSpec(table, "BusinessCategoryId", ["BusinessCategoryId", "BusinessTypeId", "IndustryTypeId", "Name", "Description", "SortOrder", "IsActive"], ["BusinessTypeId", "IndustryTypeId", "Name", "Description", "SortOrder", "IsActive"], "IsDeleted", ["Name"]),
            "Tenants" => new ResourceSpec(table, "TenantId", ["TenantId", "TenantCode", "TenantName", "CompanyName", "DatabaseName", "PlanId", "ContactEmail", "AdminUsername", "Status", "CreatedDate", "ModifiedDate"], ["TenantName", "CompanyName", "PlanId", "ContactEmail", "Status", "ModifiedBy"], "IsDeleted", ["TenantCode", "TenantName", "CompanyName"]),
            "Plans" => new ResourceSpec(table, "PlanId", ["PlanId", "PlanCode", "PlanName", "Description", "CountryCode", "CountryName", "CurrencyCode", "MonthlyPrice", "AnnualPrice", "MaxUsers", "MaxCompanies", "IsActive", "CreatedDate", "ModifiedDate"], ["PlanCode", "PlanName", "Description", "CountryCode", "CountryName", "CurrencyCode", "MonthlyPrice", "AnnualPrice", "MaxUsers", "MaxCompanies", "IsActive"], "IsDeleted", ["PlanCode", "PlanName"]),
            "Subscriptions" => new ResourceSpec(table, "SubscriptionId", ["SubscriptionId", "TenantId", "PlanId", "StartDate", "EndDate", "Amount", "Status", "CreatedDate", "ModifiedDate"], ["TenantId", "PlanId", "StartDate", "EndDate", "Amount", "Status"], "IsDeleted", ["Status"]),
            "PlanFeatures" => new ResourceSpec(table, "PlanFeatureId", ["PlanFeatureId", "PlanId", "FeatureCode", "FeatureName", "IsEnabled", "LimitValue", "CreatedAt", "ModifiedAt"], ["PlanId", "FeatureCode", "FeatureName", "IsEnabled", "LimitValue"], null, ["FeatureCode", "FeatureName"], "PlanId"),
            "SubscriptionPolicies" => new ResourceSpec(table, "PolicyId", ["PolicyId", "PolicyCode", "TrialDays", "GracePeriodDays", "AllowUpgrade", "AllowDowngrade", "AutoRenewDefault", "CancellationPolicy", "IsActive", "CreatedAt", "ModifiedAt"], ["PolicyCode", "TrialDays", "GracePeriodDays", "AllowUpgrade", "AllowDowngrade", "AutoRenewDefault", "CancellationPolicy", "IsActive"], "IsActive", ["PolicyCode"]),
            "TenantEntitlements" => new ResourceSpec(table, "EntitlementId", ["EntitlementId", "TenantId", "FeatureCode", "IsEnabled", "LimitValue", "EffectiveFrom", "EffectiveTo", "CreatedAt", "ModifiedAt"], ["TenantId", "FeatureCode", "IsEnabled", "LimitValue", "EffectiveFrom", "EffectiveTo"], null, ["FeatureCode"], "TenantId"),
            "UsageRecords" => new ResourceSpec(table, "UsageRecordId", ["UsageRecordId", "TenantId", "MetricCode", "Quantity", "PeriodStart", "PeriodEnd", "RecordedAt"], ["TenantId", "MetricCode", "Quantity", "PeriodStart", "PeriodEnd", "IdempotencyKey"], null, ["MetricCode"], "TenantId"),
            "TenantDefaultSettings" => new ResourceSpec(table, "DefaultSettingId", ["DefaultSettingId", "Category", "SettingKey", "DefaultValue", "DataType", "Description", "ApplyToNewTenants", "IsActive", "CreatedAt", "ModifiedAt"], ["Category", "SettingKey", "DefaultValue", "DataType", "Description", "ApplyToNewTenants", "IsActive"], "IsActive", ["SettingKey", "Category"]),
            "TenantProvisioningHistory" => new ResourceSpec(table, "ProvisioningHistoryId", ["ProvisioningHistoryId", "TenantId", "Operation", "Status", "StartedAt", "CompletedAt", "ErrorCode", "ErrorDetails", "AttemptNumber", "PerformedBy"], ["TenantId", "Operation", "Status", "StartedAt", "CompletedAt", "ErrorCode", "ErrorDetails", "AttemptNumber", "PerformedBy"], null, ["Status", "Operation"], "TenantId"),
            "BillingSettings" => new ResourceSpec(table, "BillingSettingId", ["BillingSettingId", "SettingKey", "SettingValue", "Description", "UpdatedBy", "UpdatedAt"], ["SettingKey", "SettingValue", "Description", "UpdatedBy"], null, ["SettingKey"]),
            "BillingInvoices" => new ResourceSpec(table, "InvoiceId", ["InvoiceId", "TenantId", "SubscriptionId", "InvoiceNumber", "CurrencyCode", "Subtotal", "TaxAmount", "TotalAmount", "Status", "IssuedAt", "DueAt", "PaidAt", "CreatedAt"], ["TenantId", "SubscriptionId", "InvoiceNumber", "CurrencyCode", "Subtotal", "TaxAmount", "TotalAmount", "Status", "IssuedAt", "DueAt", "PaidAt"], null, ["InvoiceNumber", "Status"], "TenantId"),
            "BillingPayments" => new ResourceSpec(table, "PaymentId", ["PaymentId", "TenantId", "InvoiceId", "ProviderCode", "ProviderTransactionId", "Amount", "CurrencyCode", "Status", "AttemptedAt", "CompletedAt"], ["TenantId", "InvoiceId", "ProviderCode", "ProviderTransactionId", "Amount", "CurrencyCode", "Status", "AttemptedAt", "CompletedAt"], null, ["ProviderCode", "Status"], "TenantId"),
            "PaymentProviders" => new ResourceSpec(table, "PaymentProviderId", ["PaymentProviderId", "ProviderCode", "ProviderName", "IsEnabled", "Environment", "SecretReference", "CreatedAt", "ModifiedAt"], ["ProviderCode", "ProviderName", "IsEnabled", "Environment", "SecretReference"], null, ["ProviderCode", "ProviderName"]),
            "PlatformSecurityPolicies" => new ResourceSpec(table, "PolicyId", ["PolicyId", "PolicyCode", "MfaRequired", "SessionTimeoutMinutes", "MaxFailedLoginAttempts", "LockoutMinutes", "IsActive", "UpdatedBy", "UpdatedAt"], ["PolicyCode", "MfaRequired", "SessionTimeoutMinutes", "MaxFailedLoginAttempts", "LockoutMinutes", "IsActive", "UpdatedBy"], null, ["PolicyCode"]),
            "RefreshTokens" => new ResourceSpec(table, "RefreshTokenId", ["RefreshTokenId", "PlatformUserId", "ExpiryDate", "IsRevoked", "CreatedDate", "RevokedDate"], [], null, ["PlatformUserId"]),
            "CommunicationProviders" => new ResourceSpec(table, "CommunicationProviderId", ["CommunicationProviderId", "ProviderCode", "ProviderName", "Channel", "IsEnabled", "Environment", "SecretReference", "CreatedAt", "ModifiedAt"], ["ProviderCode", "ProviderName", "Channel", "IsEnabled", "Environment", "ConfigurationJson", "SecretReference"], null, ["ProviderCode", "ProviderName"]),
            "NotificationTemplates" => new ResourceSpec(table, "TemplateId", ["TemplateId", "TenantId", "TemplateCode", "Channel", "LanguageCode", "Subject", "Body", "IsActive", "CreatedAt", "ModifiedAt"], ["TenantId", "TemplateCode", "Channel", "LanguageCode", "Subject", "Body", "IsActive"], null, ["TemplateCode", "Channel"], "TenantId"),
            "IntegrationProviders" => new ResourceSpec(table, "IntegrationProviderId", ["IntegrationProviderId", "ProviderCode", "ProviderName", "IsEnabled", "SecretReference", "CreatedAt", "ModifiedAt"], ["ProviderCode", "ProviderName", "IsEnabled", "ConfigurationJson", "SecretReference"], null, ["ProviderCode", "ProviderName"]),
            "ApiCredentials" => new ResourceSpec(table, "ApiCredentialId", ["ApiCredentialId", "TenantId", "CredentialName", "KeyPrefix", "ExpiresAt", "RevokedAt", "CreatedAt", "CreatedBy"], ["TenantId", "CredentialName", "ScopesJson", "ExpiresAt"], null, ["CredentialName"], "TenantId"),
            "Webhooks" => new ResourceSpec(table, "WebhookId", ["WebhookId", "TenantId", "WebhookName", "TargetUrl", "EventTypesJson", "IsEnabled", "CreatedAt", "ModifiedAt"], ["TenantId", "WebhookName", "TargetUrl", "EventTypesJson", "SecretReference", "IsEnabled"], null, ["WebhookName"], "TenantId"),
            "AuditLogs" => new ResourceSpec(table, "AuditLogId", ["AuditLogId", "TenantId", "EntityName", "EntityId", "Action", "PerformedBy", "PerformedDate", "IpAddress"], [], null, ["EntityName", "EntityId", "Action", "PerformedBy"], "TenantId"),
            "CompliancePolicies" => new ResourceSpec(table, "CompliancePolicyId", ["CompliancePolicyId", "PolicyCode", "RetentionDays", "DataResidencyCode", "IsEnabled", "UpdatedBy", "UpdatedAt"], ["PolicyCode", "RetentionDays", "DataResidencyCode", "IsEnabled", "UpdatedBy"], null, ["PolicyCode"]),
            "BackupPolicies" => new ResourceSpec(table, "BackupPolicyId", ["BackupPolicyId", "TenantId", "PolicyName", "FrequencyCode", "RetentionDays", "IsEnabled", "UpdatedBy", "UpdatedAt"], ["TenantId", "PolicyName", "FrequencyCode", "RetentionDays", "IsEnabled", "UpdatedBy"], null, ["PolicyName"], "TenantId"),
            "Migrations" => new ResourceSpec(table, "MigrationId", ["MigrationId", "Version", "MigrationCode", "MigrationName", "ScriptName", "IsActive"], [], null, ["MigrationCode", "MigrationName"]),
            "MaintenancePolicies" => new ResourceSpec(table, "MaintenancePolicyId", ["MaintenancePolicyId", "PolicyCode", "IsEnabled", "Message", "AllowPlatformAdminAccess", "UpdatedBy", "UpdatedAt"], ["PolicyCode", "IsEnabled", "Message", "AllowPlatformAdminAccess", "UpdatedBy"], null, ["PolicyCode"]),
            "MaintenanceWindows" => new ResourceSpec(table, "MaintenanceWindowId", ["MaintenanceWindowId", "TenantId", "Title", "Message", "StartsAt", "EndsAt", "Status", "Reason", "CreatedBy", "CreatedAt"], ["TenantId", "Title", "Message", "StartsAt", "EndsAt", "Status", "Reason", "CreatedBy"], null, ["Title", "Status"], "TenantId"),
            "MaintenanceHistory" => new ResourceSpec(table, "MaintenanceHistoryId", ["MaintenanceHistoryId", "MaintenanceWindowId", "TenantId", "Action", "ActorId", "ActionAt", "Details"], [], null, ["Action", "ActorId"], "TenantId"),
            "SupportSettings" => new ResourceSpec(table, "SupportSettingId", ["SupportSettingId", "SettingKey", "SettingValue", "UpdatedBy", "UpdatedAt"], ["SettingKey", "SettingValue", "UpdatedBy"], null, ["SettingKey"]),
            "ServiceAnnouncements" => new ResourceSpec(table, "AnnouncementId", ["AnnouncementId", "TenantId", "Title", "Message", "StartsAt", "EndsAt", "Status", "TargetAudience", "CreatedBy", "CreatedAt"], ["TenantId", "Title", "Message", "StartsAt", "EndsAt", "Status", "TargetAudience", "CreatedBy"], null, ["Title", "Status"], "TenantId"),
            "TenantConnections" => new ResourceSpec(table, "ConnectionId", ["ConnectionId", "TenantId", "ServerName", "DatabaseName", "IsActive", "CreatedBy", "CreatedDate"], [], null, ["ServerName", "DatabaseName"], "TenantId"),
            _ => throw new InvalidOperationException("Unmapped platform resource " + table)
        };
        return new ResourceRoute(spec, id, parentColumn, parentId);
    }

    private static Dictionary<string, object?> ReadValues(JsonElement body, string[] allowed)
    {
        var values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in body.EnumerateObject())
        {
            var allowedName = allowed.FirstOrDefault(c => c.Equals(property.Name, StringComparison.OrdinalIgnoreCase));
            if (allowedName is null) continue;
            values[allowedName] = property.Value.ValueKind switch
            {
                JsonValueKind.String => property.Value.GetString(),
                JsonValueKind.Number when property.Value.TryGetInt64(out var longValue) => longValue,
                JsonValueKind.Number => property.Value.GetDecimal(),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Null => null,
                _ => property.Value.GetRawText()
            };
        }
        return values;
    }

    private static string? ValidatePayload(string table, JsonElement body)
    {
        if (table == "Countries")
        {
            if (GetString(body, "CountryCode")?.Trim().Length != 2) return "CountryCode must contain exactly two characters.";
            if (string.IsNullOrWhiteSpace(GetString(body, "CountryName"))) return "CountryName is required.";
            if (GetString(body, "CountryName")!.Length > 100 || (GetString(body, "PhoneCode")?.Length ?? 0) > 10) return "CountryName or PhoneCode is too long.";
        }
        if (table == "Currencies")
        {
            if (GetString(body, "CurrencyCode")?.Trim().Length != 3) return "CurrencyCode must contain exactly three characters.";
            if (string.IsNullOrWhiteSpace(GetString(body, "CurrencyName")) || string.IsNullOrWhiteSpace(GetString(body, "CurrencySymbol"))) return "CurrencyName and CurrencySymbol are required.";
            if (GetString(body, "CurrencyName")!.Length > 100 || GetString(body, "CurrencySymbol")!.Length > 10) return "CurrencyName or CurrencySymbol is too long.";
            var decimalPlaces = GetInt(body, "DecimalPlaces");
            if (decimalPlaces is null || decimalPlaces is < 0 or > 4) return "DecimalPlaces must be between zero and four.";
        }
        if (table == "TimeZones")
        {
            if (string.IsNullOrWhiteSpace(GetString(body, "TimeZoneCode")) || GetString(body, "TimeZoneCode")!.Length > 100) return "TimeZoneCode is required and must be at most 100 characters.";
            if (string.IsNullOrWhiteSpace(GetString(body, "TimeZoneName")) || GetString(body, "TimeZoneName")!.Length > 150) return "TimeZoneName is required and must be at most 150 characters.";
            if ((GetString(body, "UtcOffset")?.Length ?? 0) > 10) return "UtcOffset must be at most 10 characters.";
        }
        if (table == "Languages")
        {
            if (string.IsNullOrWhiteSpace(GetString(body, "LanguageCode")) || GetString(body, "LanguageCode")!.Length > 10) return "LanguageCode is required and must be at most 10 characters.";
            if (string.IsNullOrWhiteSpace(GetString(body, "LanguageName")) || GetString(body, "LanguageName")!.Length > 100) return "LanguageName is required and must be at most 100 characters.";
            if ((GetString(body, "NativeName")?.Length ?? 0) > 100) return "NativeName must be at most 100 characters.";
        }
        if (table == "States")
        {
            if (GetInt(body, "CountryId") is null or <= 0) return "CountryId is required.";
            if (string.IsNullOrWhiteSpace(GetString(body, "StateCode")) || GetString(body, "StateCode")!.Length > 10) return "StateCode is required and must be at most 10 characters.";
            if (string.IsNullOrWhiteSpace(GetString(body, "Name")) || GetString(body, "Name")!.Length > 100) return "Name is required and must be at most 100 characters.";
            if ((GetString(body, "GSTStateCode")?.Length ?? 0) > 10) return "GSTStateCode must be at most 10 characters.";
        }
        if (table == "Cities")
        {
            if (GetInt(body, "StateId") is null or <= 0) return "StateId is required.";
            if (string.IsNullOrWhiteSpace(GetString(body, "Name")) || GetString(body, "Name")!.Length > 100) return "Name is required and must be at most 100 characters.";
            if ((GetString(body, "PostalCode")?.Length ?? 0) > 10) return "PostalCode must be at most 10 characters.";
            var latitude = GetDecimal(body, "Latitude");
            if (latitude is < -90 or > 90) return "Latitude must be between -90 and 90.";
            var longitude = GetDecimal(body, "Longitude");
            if (longitude is < -180 or > 180) return "Longitude must be between -180 and 180.";
        }
        if (table == "BillingInvoices")
        {
            var subtotal = GetDecimal(body, "Subtotal");
            var tax = GetDecimal(body, "TaxAmount");
            var total = GetDecimal(body, "TotalAmount");
            if (subtotal is null || tax is null || total is null || subtotal < 0 || tax < 0 || total < 0)
                return "Invoice amounts must be present and cannot be negative.";
            if (decimal.Abs(total.Value - subtotal.Value - tax.Value) > 0.0001m)
                return "TotalAmount must equal Subtotal plus TaxAmount.";
            var due = GetDate(body, "DueAt");
            var issued = GetDate(body, "IssuedAt");
            if (due is not null && issued is not null && due < issued) return "DueAt cannot be earlier than IssuedAt.";
        }
        if (table == "ServiceAnnouncements")
        {
            var title = GetString(body, "Title")?.Trim();
            var message = GetString(body, "Message")?.Trim();
            if (string.IsNullOrWhiteSpace(title)) return "Title is required.";
            if (string.IsNullOrWhiteSpace(message)) return "Message is required.";
            if (title.Length > 200) return "Title must be at most 200 characters.";
            if (message.Length > 4000) return "Message must be at most 4000 characters.";
            if (string.IsNullOrWhiteSpace(GetString(body, "Status"))) return "Status is required.";
        }
        if (table == "BillingPayments")
        {
            var amount = GetDecimal(body, "Amount");
            if (amount is null || amount <= 0) return "Payment Amount must be greater than zero.";
        }
        if (table == "Webhooks")
        {
            var target = GetString(body, "TargetUrl");
            if (string.IsNullOrWhiteSpace(target) || !Uri.TryCreate(target, UriKind.Absolute, out var uri)
                || uri.Scheme != Uri.UriSchemeHttps || uri.IsLoopback || IPAddress.TryParse(uri.Host, out var address) && IPAddress.IsLoopback(address))
                return "Webhook TargetUrl must be an absolute HTTPS URL and cannot target localhost.";
            if (!ValidJson(body, "EventTypesJson")) return "EventTypesJson must contain valid JSON.";
        }
        if (table == "ApiCredentials" && !ValidJson(body, "ScopesJson")) return "ScopesJson must contain valid JSON.";
        if ((table is "CommunicationProviders" or "IntegrationProviders") && TryProperty(body, "ConfigurationJson", out _))
        {
            if (!ValidJson(body, "ConfigurationJson")) return "ConfigurationJson must contain valid JSON.";
            using var configuration = JsonDocument.Parse(GetString(body, "ConfigurationJson")!);
            if (ContainsSecretProperty(configuration.RootElement)) return "Provider credentials must be stored in a secret vault and referenced by SecretReference.";
        }
        if (table == "NotificationTemplates")
        {
            var subject = GetString(body, "Subject");
            if (subject?.Length > 250) return "Template Subject must be at most 250 characters.";
        }
        return null;
    }

    /// <summary>
    /// Master write-time reference guards. State rows must point at an existing
    /// country; city rows must point at an existing undeleted state, and
    /// <c>CountryId</c> for cities is always re-derived from that state on the
    /// server so the client cannot bind a city to a mismatched country.
    /// </summary>
    private static async Task<string?> ValidateMasterReferencesAsync(System.Data.IDbConnection db, string table, Dictionary<string, object?> values)
    {
        if (table == "Plans")
        {
            // Plans price in an explicit currency of an explicit country; both
            // codes must exist in the active regional masters, matching the
            // typed-stack guard in PlanService.EnsurePlanReferencesAsync.
            if (values.TryGetValue("CountryCode", out var planCountry) && planCountry is not null)
            {
                var countryExists = await Dapper.SqlMapper.ExecuteScalarAsync<int>(db,
                    "SELECT COUNT(1) FROM dbo.Countries WHERE UPPER(CountryCode) = UPPER(@code) AND IsActive = 1;",
                    new { code = planCountry.ToString()?.Trim() });
                if (countryExists == 0) return $"Country '{planCountry}' does not exist in the Countries master (or is inactive).";
            }
            if (values.TryGetValue("CurrencyCode", out var planCurrency) && planCurrency is not null)
            {
                var currencyExists = await Dapper.SqlMapper.ExecuteScalarAsync<int>(db,
                    "SELECT COUNT(1) FROM dbo.Currencies WHERE UPPER(CurrencyCode) = UPPER(@code) AND IsActive = 1;",
                    new { code = planCurrency.ToString()?.Trim() });
                if (currencyExists == 0) return $"Currency '{planCurrency}' does not exist in the Currencies master (or is inactive).";
            }
        }
        if (table == "States")
        {
            if (!values.TryGetValue("CountryId", out var countryValue)
                || !int.TryParse(countryValue?.ToString(), out var countryId) || countryId <= 0)
                return "CountryId is required.";
            var countryExists = await Dapper.SqlMapper.ExecuteScalarAsync<int>(db,
                "SELECT COUNT(1) FROM dbo.Countries WHERE CountryId = @countryId;", new { countryId });
            return countryExists > 0 ? null : "The selected country does not exist.";
        }
        if (table == "Cities")
        {
            if (!values.TryGetValue("StateId", out var stateValue)
                || !int.TryParse(stateValue?.ToString(), out var stateId) || stateId <= 0)
                return "StateId is required.";
            var state = await Dapper.SqlMapper.QueryFirstOrDefaultAsync<int?>(db,
                "SELECT CountryId FROM dbo.States WHERE StateId = @stateId AND IsDeleted = 0;", new { stateId });
            if (state is null) return "The selected state does not exist or was deleted.";
            // CountryId always comes from the selected state, never from the client.
            values["CountryId"] = state.Value;
        }
        if (table is "BusinessTypes" or "IndustryTypes" or "BusinessCategories")
        {
            if (!values.TryGetValue("Name", out var rawName) || string.IsNullOrWhiteSpace(rawName?.ToString()))
                return "Name is required.";
            var maxNameLength = table == "BusinessCategories" ? 150 : 100;
            if (rawName.ToString()!.Trim().Length > maxNameLength) return $"Name must be at most {maxNameLength} characters.";
            values["Name"] = rawName.ToString()!.Trim();
            if (values.TryGetValue("Description", out var description) &&
                (description?.ToString()?.Length ?? 0) > (table == "BusinessCategories" ? 500 : 250))
                return "Description is too long.";
            if (values.TryGetValue("SortOrder", out var sort) &&
                (!int.TryParse(sort?.ToString(), out var order) || order < 0))
                return "SortOrder must be a non-negative integer.";
        }
        if (table is "IndustryTypes" or "BusinessCategories")
        {
            if (!values.TryGetValue("BusinessTypeId", out var rawType) ||
                !int.TryParse(rawType?.ToString(), out var businessTypeId) || businessTypeId <= 0)
                return "Business Type is required.";
            var businessExists = await Dapper.SqlMapper.ExecuteScalarAsync<int>(db,
                "SELECT COUNT(1) FROM dbo.BusinessTypes WHERE BusinessTypeId = @businessTypeId AND IsDeleted = 0 AND IsActive = 1;",
                new { businessTypeId });
            if (businessExists == 0) return "Selected Business Type is unavailable.";
        }
        if (table == "BusinessCategories")
        {
            if (!values.TryGetValue("IndustryTypeId", out var rawIndustry) ||
                !int.TryParse(rawIndustry?.ToString(), out var industryTypeId) || industryTypeId <= 0)
                return "Industry Type is required.";
            var businessTypeId = Convert.ToInt32(values["BusinessTypeId"]);
            var industryExists = await Dapper.SqlMapper.ExecuteScalarAsync<int>(db,
                "SELECT COUNT(1) FROM dbo.IndustryTypes WHERE IndustryTypeId = @industryTypeId AND BusinessTypeId = @businessTypeId AND IsDeleted = 0 AND IsActive = 1;",
                new { industryTypeId, businessTypeId });
            if (industryExists == 0) return "Selected Industry Type does not belong to the Business Type or is unavailable.";
        }
        return null;
    }

    private sealed record PlanSnapshot(decimal MonthlyPrice, string CurrencyCode);

    private static async Task<bool> HasDuplicateMasterCodeAsync(System.Data.IDbConnection db, string table, IReadOnlyDictionary<string, object?> values, long? exceptId = null)
    {
        if (table is "BusinessTypes" or "IndustryTypes" or "BusinessCategories")
        {
            if (!values.TryGetValue("Name", out var name) || name is null) return false;
            var classificationIdColumn = table switch { "BusinessTypes" => "BusinessTypeId", "IndustryTypes" => "IndustryTypeId", _ => "BusinessCategoryId" };
            var activeOnly = table == "BusinessCategories" ? " AND IsDeleted = 0" : "";
            return await Dapper.SqlMapper.ExecuteScalarAsync<int>(db,
                $"SELECT COUNT(1) FROM dbo.[{table}] WHERE [Name] = @name{activeOnly} AND (@exceptId IS NULL OR [{classificationIdColumn}] <> @exceptId);",
                new { name = name.ToString()?.Trim(), exceptId }) > 0;
        }
        if (table == "States")
        {
            if (!values.TryGetValue("StateCode", out var stateCode) || stateCode is null
                || !values.TryGetValue("CountryId", out var stateCountry)) return false;
            return await Dapper.SqlMapper.ExecuteScalarAsync<int>(db,
                "SELECT COUNT(1) FROM dbo.States WHERE CountryId = @countryId AND StateCode = @code AND (@exceptId IS NULL OR StateId <> @exceptId);",
                new { countryId = stateCountry, code = stateCode.ToString()?.Trim(), exceptId }) > 0;
        }
        if (table == "Cities")
        {
            if (!values.TryGetValue("Name", out var cityName) || cityName is null
                || !values.TryGetValue("StateId", out var cityState)) return false;
            return await Dapper.SqlMapper.ExecuteScalarAsync<int>(db,
                "SELECT COUNT(1) FROM dbo.Cities WHERE StateId = @stateId AND Name = @name AND (@exceptId IS NULL OR CityId <> @exceptId);",
                new { stateId = cityState, name = cityName.ToString()?.Trim(), exceptId }) > 0;
        }
        var (column, keyColumn) = table switch
        {
            "Countries" => ("CountryCode", "CountryCode"),
            "Currencies" => ("CurrencyCode", "CurrencyCode"),
            "TimeZones" => ("TimeZoneCode", "TimeZoneCode"),
            "Languages" => ("LanguageCode", "LanguageCode"),
            _ => (string.Empty, string.Empty)
        };
        if (column.Length == 0 || !values.TryGetValue(keyColumn, out var value) || value is null) return false;
        var idColumn = table switch { "Countries" => "CountryId", "Currencies" => "CurrencyId", "TimeZones" => "TimeZoneId", _ => "LanguageId" };
        return await Dapper.SqlMapper.ExecuteScalarAsync<int>(db,
            $"SELECT COUNT(1) FROM dbo.[{table}] WHERE [{column}] = @code AND (@exceptId IS NULL OR [{idColumn}] <> @exceptId);",
            new { code = value.ToString()?.Trim(), exceptId }) > 0;
    }

    private static bool ContainsSecretProperty(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                var normalized = property.Name.Replace("_", string.Empty, StringComparison.Ordinal).Replace("-", string.Empty, StringComparison.Ordinal);
                if (new[] { "password", "secret", "token", "apikey", "accesskey", "privatekey", "clientsecret" }
                    .Any(sensitive => normalized.Contains(sensitive, StringComparison.OrdinalIgnoreCase))) return true;
                if (ContainsSecretProperty(property.Value)) return true;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            return element.EnumerateArray().Any(ContainsSecretProperty);
        }
        return false;
    }

    private static bool ValidJson(JsonElement body, string name)
    {
        var value = GetString(body, name);
        if (string.IsNullOrWhiteSpace(value)) return false;
        try { using var _ = JsonDocument.Parse(value); return true; }
        catch (JsonException) { return false; }
    }

    private static string? GetString(JsonElement body, string name) => TryProperty(body, name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static int? GetInt(JsonElement body, string name) => TryProperty(body, name, out var value) && value.TryGetInt32(out var result) ? result : null;
    private static long? GetLong(JsonElement body, string name) => TryProperty(body, name, out var value) && value.TryGetInt64(out var result) ? result : null;
    private static decimal? GetDecimal(JsonElement body, string name) => TryProperty(body, name, out var value) && value.TryGetDecimal(out var result) ? result : null;
    private static bool? GetBool(JsonElement body, string name) => TryProperty(body, name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : null;
    private static DateTime? GetDate(JsonElement body, string name) => DateTime.TryParse(GetString(body, name) ?? string.Empty, out var result) ? result : null;
    private static bool TryProperty(JsonElement body, string name, out JsonElement value)
    {
        value = default;
        if (body.ValueKind != JsonValueKind.Object) return false;
        foreach (var property in body.EnumerateObject())
        {
            if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }
        return false;
    }
    private static string[] Parts(string path) => path.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
    private static bool Eq(string[] parts, params string[] expected) => parts.Length == expected.Length && parts.Zip(expected).All(p => p.First.Equals(p.Second, StringComparison.OrdinalIgnoreCase));
    private static bool Eq(string part, string expected) => part.Equals(expected, StringComparison.OrdinalIgnoreCase);

    private sealed record ResourceSpec(string Table, string IdColumn, string[] ReadColumns, string[] WriteColumns, string? SoftDeleteColumn, string[] SearchColumns, string? ParentColumn = null);
    private sealed record ResourceRoute(ResourceSpec Spec, long? Id = null, string? ParentColumn = null, int? ParentId = null);
}
