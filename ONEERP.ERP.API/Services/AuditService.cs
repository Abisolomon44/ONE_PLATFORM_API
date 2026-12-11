using System.Data;
using System.Security.Claims;
using System.Text.Json;
using ONEERP.ERP.API.Models;
using ONEERP.ERP.API.Repositories;
using ONEERP.ERP.API.Security;
using SharedClaimTypes = ONEERP.Shared.Constants.ClaimTypes;

namespace ONEERP.ERP.API.Services;

/// <summary>
/// Trusted, server-side audit writer. Actor, tenant, company and request
/// context are always taken from the authenticated principal and the HTTP
/// context — never from a request body.
/// </summary>
public interface IAuditService
{
    /// <summary>
    /// Backwards-compatible entry point used by the existing master-data
    /// services. Context is filled in automatically.
    /// </summary>
    Task WriteAsync(string entityName, string? entityId, string action, string? performedBy);

    /// <summary>
    /// Full event write. Pass the business connection/transaction to make the
    /// audit row commit atomically with the change it describes.
    /// </summary>
    Task WriteEventAsync(AuditEvent auditEvent, IDbConnection? connection = null, IDbTransaction? transaction = null);
}

public class AuditService : IAuditService
{
    private const int MaxReasonLength = 500;

    private readonly IAuditLogRepository _repository;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly Data.TenantAccessor _tenant;

    public AuditService(
        IAuditLogRepository repository,
        IHttpContextAccessor httpContextAccessor,
        Data.TenantAccessor tenant)
    {
        _repository = repository;
        _httpContextAccessor = httpContextAccessor;
        _tenant = tenant;
    }

    public Task WriteAsync(string entityName, string? entityId, string action, string? performedBy)
        => WriteEventAsync(new AuditEvent
        {
            EntityType = entityName,
            EntityId = entityId,
            Action = action,
            ModuleCode = AuditModules.Infer(entityName),
            EventType = AuditEventTypes.ForAction(action),
            PerformedBy = performedBy
        });

    public Task WriteEventAsync(
        AuditEvent auditEvent,
        IDbConnection? connection = null,
        IDbTransaction? transaction = null)
    {
        // Events raised before a tenant is resolved (for example an unknown
        // username on the login endpoint) cannot be persisted: the audit table
        // lives inside the tenant database. Skipping is intentional — throwing
        // here would turn an audit gap into a failed sign-in.
        if (connection is null && string.IsNullOrWhiteSpace(_tenant.ConnectionString))
            return Task.CompletedTask;

        var http = _httpContextAccessor.HttpContext;
        var user = http?.User;

        var log = new AuditLog
        {
            EntityName = Trim(auditEvent.EntityType, 100) ?? string.Empty,
            EntityId = Trim(auditEvent.EntityId, 50),
            Action = Trim(auditEvent.Action, 50) ?? string.Empty,
            PerformedBy = Trim(auditEvent.PerformedBy, 100) ?? ClaimValue(user, ClaimTypes.Name),
            PerformedDate = DateTime.UtcNow,
            OldValues = AuditSanitizer.SanitizeJson(auditEvent.BeforeData),
            NewValues = AuditSanitizer.SanitizeJson(auditEvent.AfterData),
            IpAddress = Trim(http?.Connection.RemoteIpAddress?.ToString(), 50),

            TenantId = ClaimInt(user, SharedClaimTypes.TenantId),
            CompanyId = auditEvent.CompanyId ?? ClaimInt(user, SharedClaimTypes.CompanyId),
            BranchId = auditEvent.BranchId,
            ActorUserId = auditEvent.ActorUserId ?? ClaimInt(user, ClaimTypes.NameIdentifier),
            ActorDisplayName = Trim(auditEvent.ActorDisplayName, 200)
                ?? ClaimValue(user, ClaimTypes.GivenName)
                ?? Trim(auditEvent.PerformedBy, 200),

            EventType = Trim(auditEvent.EventType, 50) ?? AuditEventTypes.Business,
            ModuleCode = Trim(auditEvent.ModuleCode, 50),
            Outcome = AuditOutcomes.All.Contains(auditEvent.Outcome ?? string.Empty)
                ? auditEvent.Outcome!
                : AuditOutcomes.Success,
            Reason = Trim(auditEvent.Reason, MaxReasonLength),
            RequestId = Trim(auditEvent.RequestId, 100) ?? Trim(http?.TraceIdentifier, 100),
            CorrelationId = Trim(auditEvent.CorrelationId, 100) ?? CorrelationId(http),
            Source = AuditSources.All.Contains(auditEvent.Source ?? string.Empty)
                ? auditEvent.Source!
                : AuditSources.Api,
            ErrorCode = Trim(auditEvent.ErrorCode, 50),
            Metadata = AuditSanitizer.SanitizeJson(LoginDeviceMetadata(auditEvent, http))
        };

        return _repository.InsertAsync(log, connection, transaction);
    }

    private static string? CorrelationId(HttpContext? http)
    {
        var header = http?.Request.Headers["X-Correlation-Id"].FirstOrDefault();
        return Trim(header, 100) ?? Trim(http?.TraceIdentifier, 100);
    }

    private static string? LoginDeviceMetadata(AuditEvent auditEvent, HttpContext? http)
    {
        if (auditEvent.Action is not ("Login" or "LoginFailed"))
            return auditEvent.Metadata;

        var userAgent = http?.Request.Headers.UserAgent.ToString();
        if (string.IsNullOrWhiteSpace(userAgent))
            return auditEvent.Metadata;

        // User-Agent is a client-reported hint, not a trusted device identity.
        return JsonSerializer.Serialize(new { userAgent = userAgent[..Math.Min(userAgent.Length, 512)] });
    }

    private static string? ClaimValue(ClaimsPrincipal? principal, string claimType)
        => principal?.FindFirstValue(claimType);

    private static int? ClaimInt(ClaimsPrincipal? principal, string claimType)
        => int.TryParse(principal?.FindFirstValue(claimType), out var value) ? value : null;

    private static string? Trim(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}

/// <summary>Event being written by a trusted caller.</summary>
public class AuditEvent
{
    public string EntityType { get; set; } = string.Empty;
    public string? EntityId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string? ModuleCode { get; set; }
    public string? EventType { get; set; }
    public string Outcome { get; set; } = AuditOutcomes.Success;
    public string? Reason { get; set; }
    public string? BeforeData { get; set; }
    public string? AfterData { get; set; }
    public string? ErrorCode { get; set; }
    public string? Metadata { get; set; }
    public int? ActorUserId { get; set; }
    public string? ActorDisplayName { get; set; }
    public int? CompanyId { get; set; }
    public int? BranchId { get; set; }
    public string? Source { get; set; }
    public string? PerformedBy { get; set; }
    public string? RequestId { get; set; }
    public string? CorrelationId { get; set; }
}

public static class AuditEventTypes
{
    public const string Security = "Security";
    public const string Business = "Business";

    private static readonly string[] SecurityActions =
    {
        "Login", "LoginFailed", "Logout",
        "PermissionChange", "UpdatePermissions",
        "PasswordReset", "ForgotPasswordReset"
    };

    public static string ForAction(string action)
        => SecurityActions.Contains(action, StringComparer.OrdinalIgnoreCase)
            ? Security
            : Business;
}

public static class AuditModules
{
    public const string Security = "SECURITY";
    public const string Administration = "ADMIN";
    public const string Catalog = "CATALOG";
    public const string Sales = "SALES";
    public const string Purchase = "PURCHASE";
    public const string Inventory = "INVENTORY";
    public const string Payments = "PAYMENTS";

    public static readonly string[] All =
        { Security, Administration, Catalog, Sales, Purchase, Inventory, Payments };

    /// <summary>
    /// Maps an entity name onto a module code for the existing legacy callers
    /// that only pass an entity name. Unknown masters fall back to CATALOG.
    /// </summary>
    public static string Infer(string? entityName)
    {
        var name = (entityName ?? string.Empty).Trim();

        if (name.StartsWith("User", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("Role", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("Permission", StringComparison.OrdinalIgnoreCase))
            return Security;

        if (name.StartsWith("Sales", StringComparison.OrdinalIgnoreCase))
            return Sales;

        if (name.StartsWith("Purchase", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("GoodsReceipt", StringComparison.OrdinalIgnoreCase))
            return Purchase;

        if (name.StartsWith("Stock", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("Inventory", StringComparison.OrdinalIgnoreCase))
            return Inventory;

        if (name.StartsWith("Payment", StringComparison.OrdinalIgnoreCase))
            return Payments;

        if (name.StartsWith("Company", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("Branch", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("Warehouse", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("Settings", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("Tenant", StringComparison.OrdinalIgnoreCase))
            return Administration;

        return Catalog;
    }
}
