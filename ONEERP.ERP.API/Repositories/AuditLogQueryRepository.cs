using System.Data;
using System.Text;
using Dapper;
using ONEERP.ERP.API.Data;
using ONEERP.ERP.API.DTOs;
using ONEERP.ERP.API.Models;

namespace ONEERP.ERP.API.Repositories;

/// <summary>
/// Read side of the audit log. All filtering, sorting and paging happens in
/// SQL: audit history is never streamed to the browser in bulk.
///
/// Tenant isolation note: the ERP API opens a physically separate database per
/// tenant (see <see cref="TenantConnectionResolver"/>), so a query executed
/// here can only ever see the current tenant's rows. TenantId is stored for
/// diagnostics and is deliberately NOT used as a filter, because rows written
/// before migration 011 carry NULL there.
/// </summary>
public interface IAuditLogQueryRepository
{
    Task<(IReadOnlyList<AuditLog> Items, int TotalCount)> QueryAsync(
        AuditScope scope, AuditLogFilter filter, CancellationToken cancellationToken = default);

    Task<AuditLog?> GetByIdAsync(long id, AuditScope scope, CancellationToken cancellationToken = default);

    Task<AuditLogSummaryDto> GetSummaryAsync(
        AuditScope scope, AuditLogFilter filter, CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<AuditLog> Items, int TotalCount)> GetEntityHistoryAsync(
        AuditScope scope, string entityType, string entityId, int page, int pageSize,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AuditLog>> ExportAsync(
        AuditScope scope, AuditLogFilter filter, int maxRows, CancellationToken cancellationToken = default);

    /// <summary>Distinct actors that appear in the caller's visible scope.</summary>
    Task<IReadOnlyList<AuditActorDto>> GetActorsAsync(
        AuditScope scope, int maxRows, CancellationToken cancellationToken = default);
}

public class AuditLogQueryRepository : TenantRepositoryBase, IAuditLogQueryRepository
{
    /// <summary>
    /// Logical sort key -> physical column. The service whitelists the logical
    /// keys; anything reaching this map is therefore a trusted literal.
    /// </summary>
    private static readonly Dictionary<string, string> SortColumns =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["id"] = "AuditLogId",
            ["occurredAtUtc"] = "PerformedDate",
            ["actorDisplayName"] = "ActorDisplayName",
            ["moduleCode"] = "ModuleCode",
            ["actionCode"] = "[Action]",
            ["entityType"] = "EntityName",
            ["outcome"] = "Outcome",
            ["source"] = "Source"
        };

    /// <summary>Entity types whose events are security-classified.</summary>
    private const string SecurityPredicate =
        "(EventType = N'Security' OR ModuleCode = N'SECURITY' OR [Action] IN (N'Login', N'LoginFailed', N'Logout', N'PermissionChange'))";

    public AuditLogQueryRepository(
        ISqlHelper sql,
        TenantAccessor accessor,
        IPlatformDbConnectionFactory platformFactory)
        : base(sql, accessor, platformFactory)
    {
    }

    public async Task<(IReadOnlyList<AuditLog> Items, int TotalCount)> QueryAsync(
        AuditScope scope, AuditLogFilter filter, CancellationToken cancellationToken = default)
    {
        var parameters = new DynamicParameters();
        var where = BuildWhere(scope, filter, parameters);

        var sortColumn = SortColumns.TryGetValue(filter.SortByColumnOrDefault(), out var column)
            ? column
            : "PerformedDate";
        var direction = filter.SortDescending ? "DESC" : "ASC";

        parameters.Add("@offset", (filter.Page - 1) * filter.PageSize);
        parameters.Add("@pageSize", filter.PageSize);

        // The tie-breaker on AuditLogId keeps paging stable when timestamps tie.
        var sql = $@"
            SELECT AuditLogId, EntityName, EntityId, [Action], PerformedBy, PerformedDate,
                   OldValues, NewValues, IpAddress, TenantId, CompanyId, BranchId,
                   ActorUserId, ActorDisplayName, EventType, ModuleCode, Outcome, Reason,
                   RequestId, CorrelationId, Source, ErrorCode, Metadata
            FROM dbo.AuditLogs
            {where}
            ORDER BY {sortColumn} {direction}, AuditLogId DESC
            OFFSET @offset ROWS FETCH NEXT @pageSize ROWS ONLY;";

        using var connection = OpenTenant();
        var items = (await Sql.QueryAsync<AuditLog>(connection, sql, parameters)).ToList();
        var total = await CountAsync(connection, where, parameters);

        return (items, total);
    }

    public async Task<AuditLog?> GetByIdAsync(
        long id, AuditScope scope, CancellationToken cancellationToken = default)
    {
        var parameters = new DynamicParameters();
        var where = BuildWhere(scope, new AuditLogFilter(), parameters);
        parameters.Add("@id", id);

        // `where` is empty for an unrestricted caller, so the AND must only be
        // appended when a WHERE clause actually exists.
        var idPredicate = where.Length == 0
            ? "WHERE AuditLogId = @id"
            : $"{where} AND AuditLogId = @id";

        var sql = $@"
            SELECT AuditLogId, EntityName, EntityId, [Action], PerformedBy, PerformedDate,
                   OldValues, NewValues, IpAddress, TenantId, CompanyId, BranchId,
                   ActorUserId, ActorDisplayName, EventType, ModuleCode, Outcome, Reason,
                   RequestId, CorrelationId, Source, ErrorCode, Metadata
            FROM dbo.AuditLogs
            {idPredicate};";

        using var connection = OpenTenant();
        var row = await Sql.QuerySingleOrDefaultAsync<AuditLog>(connection, sql, parameters);

        // A row that exists but sits outside the caller's scope must look
        // identical to a row that does not exist.
        return row;
    }

    public async Task<AuditLogSummaryDto> GetSummaryAsync(
        AuditScope scope, AuditLogFilter filter, CancellationToken cancellationToken = default)
    {
        var parameters = new DynamicParameters();
        var where = BuildWhere(scope, filter, parameters);

        var sql = $@"
            -- SUM over an empty set yields NULL, which cannot map to a
            -- non-nullable int; COALESCE keeps an empty result a clean zero.
            SELECT
                COUNT(1) AS TotalEvents,
                COALESCE(SUM(CASE WHEN Outcome = N'Success' THEN 1 ELSE 0 END), 0) AS SuccessfulEvents,
                COALESCE(SUM(CASE WHEN Outcome = N'Failure' THEN 1 ELSE 0 END), 0) AS FailedEvents,
                COALESCE(SUM(CASE WHEN {SecurityPredicate} THEN 1 ELSE 0 END), 0) AS SecurityEvents,
                COALESCE(SUM(CASE WHEN [Action] IN (N'Create', N'Update', N'Delete', N'Post', N'Cancel', N'Reverse') THEN 1 ELSE 0 END), 0) AS DataChangeEvents
            FROM dbo.AuditLogs
            {where};";

        using var connection = OpenTenant();
        var row = await Sql.QuerySingleOrDefaultAsync<AuditLogSummaryDto>(connection, sql, parameters);
        return row ?? new AuditLogSummaryDto();
    }

    public async Task<(IReadOnlyList<AuditLog> Items, int TotalCount)> GetEntityHistoryAsync(
        AuditScope scope, string entityType, string entityId, int page, int pageSize,
        CancellationToken cancellationToken = default)
    {
        var filter = new AuditLogFilter
        {
            Page = page,
            PageSize = pageSize,
            EntityType = entityType,
            EntityId = entityId
        };
        return await QueryAsync(scope, filter, cancellationToken);
    }

    public async Task<IReadOnlyList<AuditLog>> ExportAsync(
        AuditScope scope, AuditLogFilter filter, int maxRows, CancellationToken cancellationToken = default)
    {
        var parameters = new DynamicParameters();
        var where = BuildWhere(scope, filter, parameters);
        parameters.Add("@maxRows", maxRows);

        var sql = $@"
            SELECT TOP (@maxRows)
                   AuditLogId, EntityName, EntityId, [Action], PerformedBy, PerformedDate,
                   OldValues, NewValues, IpAddress, TenantId, CompanyId, BranchId,
                   ActorUserId, ActorDisplayName, EventType, ModuleCode, Outcome, Reason,
                   RequestId, CorrelationId, Source, ErrorCode, Metadata
            FROM dbo.AuditLogs
            {where}
            ORDER BY PerformedDate DESC, AuditLogId DESC;";

        using var connection = OpenTenant();
        var rows = await Sql.QueryAsync<AuditLog>(connection, sql, parameters);
        return rows.ToList();
    }

    public async Task<IReadOnlyList<AuditActorDto>> GetActorsAsync(
        AuditScope scope, int maxRows, CancellationToken cancellationToken = default)
    {
        var parameters = new DynamicParameters();
        var where = BuildWhere(scope, new AuditLogFilter(), parameters);
        var actorPredicate = where.Length == 0
            ? "WHERE ActorUserId IS NOT NULL"
            : $"{where} AND ActorUserId IS NOT NULL";

        parameters.Add("@maxRows", maxRows);

        var sql = $@"
            SELECT TOP (@maxRows)
                   ActorUserId AS Id,
                   MAX(ActorDisplayName) AS Name,
                   COUNT(1) AS EventCount
            FROM dbo.AuditLogs
            {actorPredicate}
            GROUP BY ActorUserId
            ORDER BY COUNT(1) DESC;";

        using var connection = OpenTenant();
        var rows = await Sql.QueryAsync<AuditActorDto>(connection, sql, parameters);
        return rows.ToList();
    }

    private async Task<int> CountAsync(IDbConnection connection, string where, DynamicParameters parameters)
        => await Sql.ExecuteScalarAsync<int>(connection, $"SELECT COUNT(1) FROM dbo.AuditLogs {where};", parameters);

    /// <summary>
    /// Builds the shared WHERE clause. Only literals are concatenated; every
    /// caller-supplied value becomes a bound parameter.
    /// </summary>
    private static string BuildWhere(AuditScope scope, AuditLogFilter filter, DynamicParameters parameters)
    {
        var clauses = new List<string>();

        if (filter.FromUtc.HasValue)
        {
            clauses.Add("PerformedDate >= @fromUtc");
            parameters.Add("@fromUtc", filter.FromUtc.Value);
        }

        if (filter.ToUtc.HasValue)
        {
            clauses.Add("PerformedDate < @toUtc");
            parameters.Add("@toUtc", filter.ToUtc.Value);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            clauses.Add(@"(
                PerformedBy LIKE @search OR ActorDisplayName LIKE @search
                OR EntityName LIKE @search OR EntityId LIKE @search
                OR [Action] LIKE @search OR RequestId LIKE @search
                OR Reason LIKE @search)");
            parameters.Add("@search", "%" + EscapeLike(filter.Search) + "%");
        }

        if (filter.ActorUserId.HasValue)
        {
            clauses.Add("ActorUserId = @actorUserId");
            parameters.Add("@actorUserId", filter.ActorUserId.Value);
        }

        if (!string.IsNullOrWhiteSpace(filter.ModuleCode))
        {
            clauses.Add("ModuleCode = @moduleCode");
            parameters.Add("@moduleCode", filter.ModuleCode);
        }

        if (!string.IsNullOrWhiteSpace(filter.ActionCode))
        {
            clauses.Add("[Action] = @actionCode");
            parameters.Add("@actionCode", filter.ActionCode);
        }

        if (!string.IsNullOrWhiteSpace(filter.EntityType))
        {
            clauses.Add("EntityName = @entityType");
            parameters.Add("@entityType", filter.EntityType);
        }

        if (!string.IsNullOrWhiteSpace(filter.EntityId))
        {
            clauses.Add("EntityId = @entityId");
            parameters.Add("@entityId", filter.EntityId);
        }

        if (!string.IsNullOrWhiteSpace(filter.Outcome))
        {
            clauses.Add("Outcome = @outcome");
            parameters.Add("@outcome", filter.Outcome);
        }

        if (!string.IsNullOrWhiteSpace(filter.Source))
        {
            clauses.Add("Source = @source");
            parameters.Add("@source", filter.Source);
        }

        if (!string.IsNullOrWhiteSpace(filter.RequestId))
        {
            clauses.Add("RequestId = @requestId");
            parameters.Add("@requestId", filter.RequestId);
        }

        // Explicit company filter can never widen the caller's scope.
        if (filter.CompanyId.HasValue)
        {
            clauses.Add("CompanyId = @companyIdFilter");
            parameters.Add("@companyIdFilter", filter.CompanyId.Value);
        }

        if (filter.BranchId.HasValue)
        {
            clauses.Add("BranchId = @branchIdFilter");
            parameters.Add("@branchIdFilter", filter.BranchId.Value);
        }

        // Scope enforcement.
        if (scope.AllowedCompanyIds is not null)
        {
            clauses.Add("CompanyId IN @allowedCompanyIds");
            parameters.Add("@allowedCompanyIds", scope.AllowedCompanyIds.ToArray());
        }

        if (scope.AllowedBranchIds is not null)
        {
            clauses.Add("BranchId IN @allowedBranchIds");
            parameters.Add("@allowedBranchIds", scope.AllowedBranchIds.ToArray());
        }

        if (!scope.CanViewSecurityEvents)
            clauses.Add("NOT " + SecurityPredicate);

        return clauses.Count == 0 ? string.Empty : "WHERE " + string.Join(" AND ", clauses);
    }

    /// <summary>
    /// Escapes LIKE metacharacters so a user-supplied "%" or "[" cannot turn a
    /// bounded search into a pathological scan.
    /// </summary>
    private static string EscapeLike(string value)
    {
        var builder = new StringBuilder(value.Length + 8);
        foreach (var c in value)
        {
            if (c is '%' or '_' or '[' or ']' or '^')
                builder.Append('[').Append(c).Append(']');
            else
                builder.Append(c);
        }
        return builder.ToString();
    }
}

internal static class AuditLogFilterExtensions
{
    public static string SortByColumnOrDefault(this AuditLogFilter filter)
        => string.IsNullOrWhiteSpace(filter.SortColumn) ? "occurredAtUtc" : filter.SortColumn;
}
