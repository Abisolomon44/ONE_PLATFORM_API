using ONEERP.Shared.Constants;
using Dapper;
using ONEERP.Platform.API.Data;

namespace ONEERP.Platform.API.Services;

/// <summary>
/// Maps a platform role to the permission codes granted to it. Grants are read
/// from configuration (<c>PlatformPermissions:Roles:{role}</c>) so a new
/// read-only role can be introduced without a code change. Platform
/// administrator roles always resolve to the wildcard grant.
/// </summary>
public interface IPlatformPermissionResolver
{
    /// <summary>Permission codes granted to <paramref name="role"/>, possibly empty.</summary>
    IReadOnlyList<string> Resolve(string? role);
}

public class PlatformPermissionResolver : IPlatformPermissionResolver
{
    private const string SectionName = "PlatformPermissions:Roles";

    private static readonly string[] AdminRoles =
    {
        RoleNames.PlatformAdmin,
        RoleNames.SuperAdmin,
        RoleNames.Administrator
    };

    private readonly IConfiguration _configuration;
    private readonly IDbConnectionFactory? _connections;

    public PlatformPermissionResolver(IConfiguration configuration, IDbConnectionFactory? connections = null)
    {
        _configuration = configuration;
        _connections = connections;
    }

    public IReadOnlyList<string> Resolve(string? role)
    {
        if (string.IsNullOrWhiteSpace(role))
            return Array.Empty<string>();

        if (AdminRoles.Contains(role, StringComparer.OrdinalIgnoreCase))
            return new[] { MigrationPermissions.Wildcard };

        try
        {
            if (_connections is null) throw new InvalidOperationException("No platform database connection factory is available.");
            using var connection = _connections.CreatePlatformConnection();
            connection.Open();
            var roleRecord = connection.QueryFirstOrDefault(@"
                SELECT RoleId, PermissionsOverridden FROM dbo.PlatformRoles WHERE RoleCode = @role AND IsActive = 1;", new { role });
            if (roleRecord is not null && (bool)roleRecord.PermissionsOverridden)
            {
                return connection.Query<string>(@"
                SELECT p.PermissionCode
                FROM dbo.PlatformRoles r
                JOIN dbo.PlatformRolePermissions rp ON rp.RoleId = r.RoleId
                JOIN dbo.PlatformPermissions p ON p.PermissionId = rp.PermissionId
                WHERE r.RoleCode = @role AND r.IsActive = 1 AND p.IsActive = 1;", new { role }).ToArray();
            }
        }
        catch
        {
            // Existing deployments may not yet have applied the Platform RBAC
            // extension; keep the configured grants as a safe compatibility path.
        }

        var configured = _configuration
            .GetSection($"{SectionName}:{role}")
            .Get<string[]>() ?? Array.Empty<string>();

        return configured
            .SelectMany(p => (p ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries))
            .Select(p => p.Trim())
            .Where(p => p.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
}
