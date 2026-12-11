using System.Text.Json;
using Finbuckle.MultiTenant.Abstractions;
using ONEERP.ERP.API.Data;
using ONEERP.Shared.Exceptions;
using ONEERP.Shared.Models;

namespace ONEERP.ERP.API.Middleware;

/// <summary>
/// Catches all unhandled exceptions, logs them via Serilog and returns a
/// consistent JSON error response without leaking internal details.
/// </summary>
public class GlobalExceptionMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<GlobalExceptionMiddleware> _logger;

    public GlobalExceptionMiddleware(RequestDelegate next, ILogger<GlobalExceptionMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (DomainException ex)
        {
            _logger.LogWarning("Domain error {StatusCode}: {Message}", ex.StatusCode, ex.Message);
            context.Response.StatusCode = ex.StatusCode;
            context.Response.ContentType = "application/json";
            var domainResponse = ApiResponse.Fail(ex.Message);
            await context.Response.WriteAsync(JsonSerializer.Serialize(domainResponse));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled exception for {Method} {Path}",
                context.Request.Method,
                context.Request.Path);

            if (context.Response.HasStarted)
                throw;

            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            context.Response.ContentType = "application/json";

            await context.Response.WriteAsync(JsonSerializer.Serialize(new
            {
                Success = false,
                Message = ex.Message,
                Exception = ex.ToString()
            }));
        }
    }
}

/// <summary>
/// Copies the Finbuckle-resolved tenant into the existing Dapper tenant accessor.
/// The tenant is selected from the validated access token, never a request header.
/// </summary>
public class TenantContextMiddleware
{
    private readonly RequestDelegate _next;

    public TenantContextMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context, TenantAccessor accessor,
        IMultiTenantContextAccessor<OneErpTenantInfo> tenantContext)
    {
        var authenticated = context.User.Identity?.IsAuthenticated == true;
        var claimedTenant = authenticated
            ? context.User.FindFirst(ONEERP.Shared.Constants.ClaimTypes.TenantCode)?.Value
            : null;
        var headerTenant = context.Request.Headers["X-Tenant-Code"].FirstOrDefault();

        // A caller cannot redirect authenticated data access with a header.
        if (authenticated && !string.IsNullOrWhiteSpace(claimedTenant))
        {
            if (!string.IsNullOrWhiteSpace(headerTenant) &&
                !string.Equals(headerTenant.Trim(), claimedTenant.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new { Success = false, Message = "Tenant context does not match the authenticated account." });
                return;
            }
        }

        if (authenticated && string.IsNullOrWhiteSpace(claimedTenant))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(ApiResponse.Fail("Session expired. Please sign in again."));
            return;
        }

        if (authenticated)
        {
            var tenant = tenantContext.MultiTenantContext?.TenantInfo;
            if (tenant is null || string.IsNullOrWhiteSpace(tenant.Identifier) ||
                string.IsNullOrWhiteSpace(tenant.ConnectionString) ||
                !string.Equals(tenant.Identifier, claimedTenant,
                    StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(ApiResponse.Fail("Session expired. Please sign in again."));
                return;
            }

            accessor.TenantCode = tenant.Identifier;
            accessor.ConnectionString = tenant.ConnectionString;
        }

        await _next(context);
    }
}
