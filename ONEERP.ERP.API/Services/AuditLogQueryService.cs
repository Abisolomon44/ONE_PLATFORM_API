using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ONEERP.ERP.API.DTOs;
using ONEERP.ERP.API.Models;
using ONEERP.ERP.API.Repositories;
using ONEERP.Shared.Exceptions;
using ONEERP.Shared.Models;
using ONEERP.Shared.Constants;

namespace ONEERP.ERP.API.Services;

/// <summary>
/// Read-side audit service. Owns validation and scope resolution so the
/// repository only ever receives a normalised, already-authorized filter.
/// </summary>
public interface IAuditLogQueryService
{
    Task<PaginatedResult<AuditLogListItemDto>> ListAsync(
        AuditLogQueryRequest request, CancellationToken cancellationToken = default);

    Task<AuditLogDetailDto> GetAsync(long id, CancellationToken cancellationToken = default);

    Task<AuditLogSummaryDto> SummaryAsync(
        AuditLogQueryRequest request, CancellationToken cancellationToken = default);

    Task<PaginatedResult<AuditLogListItemDto>> EntityHistoryAsync(
        string entityType, string entityId, int page, int pageSize,
        CancellationToken cancellationToken = default);

    Task<(byte[] Content, string FileName)> ExportAsync(
        AuditLogQueryRequest request, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AuditActorDto>> GetActorsAsync(CancellationToken cancellationToken = default);
}

public class AuditLogQueryService : IAuditLogQueryService
{
    private const int DefaultPageSize = 25;
    private const int MaxPageSize = 100;
    private const int MaxExportRows = 5000;
    private const int MaxSearchLength = 200;
    private const int MaxFilterLength = 100;

    /// <summary>Logical sort keys accepted from the client.</summary>
    private static readonly string[] SortableFields =
    {
        "id", "occurredAtUtc", "actorDisplayName", "moduleCode",
        "actionCode", "entityType", "outcome", "source"
    };

    private static readonly string[] SortDirections = { "asc", "desc" };

    private readonly IAuditLogQueryRepository _repository;
    private readonly ICurrentUser _currentUser;
    private readonly IDataScopeResolver _dataScope;

    public AuditLogQueryService(
        IAuditLogQueryRepository repository,
        ICurrentUser currentUser,
        IDataScopeResolver dataScope)
    {
        _repository = repository;
        _currentUser = currentUser;
        _dataScope = dataScope;
    }

    public async Task<PaginatedResult<AuditLogListItemDto>> ListAsync(
        AuditLogQueryRequest request, CancellationToken cancellationToken = default)
    {
        var filter = Normalize(request);
        var scope = await BuildScopeAsync(cancellationToken);

        if (scope.IsEmpty)
        {
            return new PaginatedResult<AuditLogListItemDto>
            {
                Items = new List<AuditLogListItemDto>(),
                TotalCount = 0,
                PageNumber = filter.Page,
                PageSize = filter.PageSize
            };
        }

        var (items, total) = await _repository.QueryAsync(scope, filter, cancellationToken);

        return new PaginatedResult<AuditLogListItemDto>
        {
            Items = items.Select(ToListItem).ToList(),
            TotalCount = total,
            PageNumber = filter.Page,
            PageSize = filter.PageSize
        };
    }

    public async Task<AuditLogDetailDto> GetAsync(long id, CancellationToken cancellationToken = default)
    {
        if (id <= 0)
            throw new NotFoundException("Audit event was not found.");

        var scope = await BuildScopeAsync(cancellationToken);
        var row = scope.IsEmpty
            ? null
            : await _repository.GetByIdAsync(id, scope, cancellationToken);

        if (row is null)
            throw new NotFoundException("Audit event was not found.");

        return ToDetail(row, scope);
    }

    public async Task<AuditLogSummaryDto> SummaryAsync(
        AuditLogQueryRequest request, CancellationToken cancellationToken = default)
    {
        var filter = Normalize(request, forCount: true);
        var scope = await BuildScopeAsync(cancellationToken);

        if (scope.IsEmpty)
            return new AuditLogSummaryDto();

        return await _repository.GetSummaryAsync(scope, filter, cancellationToken);
    }

    public async Task<PaginatedResult<AuditLogListItemDto>> EntityHistoryAsync(
        string entityType, string entityId, int page, int pageSize,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(entityType))
            throw new DomainException("Entity type is required.", 400);

        if (string.IsNullOrWhiteSpace(entityId))
            throw new DomainException("Entity id is required.", 400);

        var safePage = page < 1 ? 1 : page;
        var safeSize = pageSize is < 1 or > MaxPageSize ? DefaultPageSize : pageSize;

        var scope = await BuildScopeAsync(cancellationToken);
        if (scope.IsEmpty)
        {
            return new PaginatedResult<AuditLogListItemDto>
            {
                Items = new List<AuditLogListItemDto>(),
                TotalCount = 0,
                PageNumber = safePage,
                PageSize = safeSize
            };
        }

        var (items, total) = await _repository.GetEntityHistoryAsync(
            scope, entityType.Trim(), entityId.Trim(), safePage, safeSize, cancellationToken);

        return new PaginatedResult<AuditLogListItemDto>
        {
            Items = items.Select(ToListItem).ToList(),
            TotalCount = total,
            PageNumber = safePage,
            PageSize = safeSize
        };
    }

    public async Task<(byte[] Content, string FileName)> ExportAsync(
        AuditLogQueryRequest request, CancellationToken cancellationToken = default)
    {
        var filter = Normalize(request, forCount: true);
        var scope = await BuildScopeAsync(cancellationToken);

        var rows = scope.IsEmpty
            ? new List<AuditLog>()
            : (await _repository.ExportAsync(scope, filter, MaxExportRows, cancellationToken)).ToList();

        var csv = new StringBuilder();
        csv.AppendLine("EventId,OccurredAtUtc,Actor,Module,Action,EntityType,EntityId,Outcome,CompanyId,BranchId,Source,RequestId");

        foreach (var row in rows)
        {
            csv.Append(Csv(row.AuditLogId.ToString())).Append(',')
               .Append(Csv(row.PerformedDate.ToString("O"))).Append(',')
               .Append(Csv(row.ActorDisplayName ?? row.PerformedBy ?? string.Empty)).Append(',')
               .Append(Csv(row.ModuleCode ?? string.Empty)).Append(',')
               .Append(Csv(row.Action)).Append(',')
               .Append(Csv(row.EntityName)).Append(',')
               .Append(Csv(row.EntityId ?? string.Empty)).Append(',')
               .Append(Csv(row.Outcome)).Append(',')
               .Append(Csv(row.CompanyId?.ToString() ?? string.Empty)).Append(',')
               .Append(Csv(row.BranchId?.ToString() ?? string.Empty)).Append(',')
               .Append(Csv(row.Source)).Append(',')
               .Append(Csv(row.RequestId ?? string.Empty))
               .AppendLine();
        }

        var fileName = $"audit-log-{DateTime.UtcNow:yyyyMMdd-HHmmss}.csv";
        return (Encoding.UTF8.GetBytes(csv.ToString()), fileName);
    }

    /// <summary>
    /// Actor options are derived from the audit table itself, so the filter
    /// never requires the caller to hold users.view.
    /// </summary>
    public async Task<IReadOnlyList<AuditActorDto>> GetActorsAsync(CancellationToken cancellationToken = default)
    {
        var scope = await BuildScopeAsync(cancellationToken);
        if (scope.IsEmpty)
            return Array.Empty<AuditActorDto>();

        return await _repository.GetActorsAsync(scope, 200, cancellationToken);
    }

    // ---------------------------------------------------------------------
    // Scope
    // ---------------------------------------------------------------------

    private async Task<AuditScope> BuildScopeAsync(CancellationToken cancellationToken)
    {
        var companies = await _dataScope.GetAllowedCompanyIdsAsync();
        var branches = await _dataScope.GetAllowedBranchIdsAsync();

        return new AuditScope
        {
            TenantId = _currentUser.TenantId,
            AllowedCompanyIds = companies,
            AllowedBranchIds = branches,
            // Super admins bypass every permission check, so they also see
            // security events without needing the narrower code.
            CanViewSecurityEvents = _currentUser.IsSuperAdmin
                || _currentUser.HasPermission(Permissions.AuditSecurityView)
        };
    }

    // ---------------------------------------------------------------------
    // Validation
    // ---------------------------------------------------------------------

    /// <summary>Pure validation helper, exposed for unit tests.</summary>
    public static AuditLogFilter Normalize(AuditLogQueryRequest request, bool forCount = false)
    {
        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize is < 1 or > MaxPageSize
            ? DefaultPageSize
            : request.PageSize;

        var from = request.FromUtc?.ToUniversalTime();
        var to = request.ToUtc?.ToUniversalTime();

        if (from.HasValue && to.HasValue && to < from)
            throw new DomainException("'toUtc' must not precede 'fromUtc'.", 400);

        var sortBy = string.IsNullOrWhiteSpace(request.SortBy) ? "occurredAtUtc" : request.SortBy.Trim();
        if (!SortableFields.Contains(sortBy, StringComparer.OrdinalIgnoreCase))
            throw new DomainException($"'{request.SortBy}' is not a sortable audit field.", 400);

        var direction = string.IsNullOrWhiteSpace(request.SortDirection)
            ? "desc"
            : request.SortDirection.Trim().ToLowerInvariant();
        if (!SortDirections.Contains(direction))
            throw new DomainException("'sortDirection' must be 'asc' or 'desc'.", 400);

        if (!string.IsNullOrEmpty(request.Outcome) &&
            !AuditOutcomes.All.Contains(request.Outcome, StringComparer.OrdinalIgnoreCase))
            throw new DomainException("'outcome' must be 'Success' or 'Failure'.", 400);

        if (!string.IsNullOrEmpty(request.Source) &&
            !AuditSources.All.Contains(request.Source, StringComparer.OrdinalIgnoreCase))
            throw new DomainException("'source' must be UI, API, Job or Integration.", 400);

        return new AuditLogFilter
        {
            Page = forCount ? 1 : page,
            PageSize = forCount ? MaxPageSize : pageSize,
            SortColumn = sortBy,
            SortDescending = direction == "desc",
            FromUtc = from,
            ToUtc = to,
            Search = Bound(request.Search, MaxSearchLength),
            ActorUserId = request.ActorUserId,
            ModuleCode = Bound(request.ModuleCode, MaxFilterLength),
            ActionCode = Bound(request.ActionCode, MaxFilterLength),
            EntityType = Bound(request.EntityType, MaxFilterLength),
            EntityId = Bound(request.EntityId, MaxFilterLength),
            Outcome = Bound(request.Outcome, 20),
            CompanyId = request.CompanyId,
            BranchId = request.BranchId,
            Source = Bound(request.Source, 20),
            RequestId = Bound(request.RequestId, MaxFilterLength)
        };
    }

    private static string? Bound(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    // ---------------------------------------------------------------------
    // Mapping
    // ---------------------------------------------------------------------

    private static AuditLogListItemDto ToListItem(AuditLog row) => new()
    {
        Id = row.AuditLogId,
        OccurredAtUtc = row.PerformedDate,
        ActorUserId = row.ActorUserId,
        ActorDisplayName = row.ActorDisplayName ?? row.PerformedBy,
        EventType = row.EventType,
        ModuleCode = row.ModuleCode,
        ActionCode = row.Action,
        EntityType = row.EntityName,
        EntityId = row.EntityId,
        Outcome = row.Outcome,
        CompanyId = row.CompanyId,
        BranchId = row.BranchId,
        RequestId = row.RequestId,
        CorrelationId = row.CorrelationId,
        Source = row.Source
    };

    private static AuditLogDetailDto ToDetail(AuditLog row, AuditScope scope)
    {
        var before = Security.AuditSanitizer.SanitizeJson(row.OldValues);
        var after = Security.AuditSanitizer.SanitizeJson(row.NewValues);

        return new AuditLogDetailDto
        {
            Id = row.AuditLogId,
            TenantId = row.TenantId,
            CompanyId = row.CompanyId,
            BranchId = row.BranchId,
            ActorUserId = row.ActorUserId,
            ActorDisplayName = row.ActorDisplayName ?? row.PerformedBy,
            OccurredAtUtc = row.PerformedDate,
            EventType = row.EventType,
            ModuleCode = row.ModuleCode,
            ActionCode = row.Action,
            EntityType = row.EntityName,
            EntityId = row.EntityId,
            Outcome = row.Outcome,
            Reason = row.Reason,
            BeforeData = before,
            AfterData = after,
            RequestId = row.RequestId,
            CorrelationId = row.CorrelationId,
            Source = row.Source,
            ErrorCode = row.ErrorCode,
            // IP is only exposed to callers allowed to see security events.
            IpAddress = scope.CanViewSecurityEvents ? row.IpAddress : null,
            Metadata = Security.AuditSanitizer.SanitizeJson(row.Metadata),
            Changes = BuildChanges(before, after)
        };
    }

    /// <summary>
    /// Builds the before/after comparison. Returns an empty list when the
    /// event captured no structured values, so the UI can say "not captured"
    /// instead of showing invented rows.
    /// </summary>
    /// <summary>Pure diff helper, exposed for unit tests.</summary>
    public static List<AuditLogChangeDto> BuildChanges(string? beforeJson, string? afterJson)
    {
        var changes = new List<AuditLogChangeDto>();
        if (string.IsNullOrWhiteSpace(beforeJson) && string.IsNullOrWhiteSpace(afterJson))
            return changes;

        var before = ParseObject(beforeJson);
        var after = ParseObject(afterJson);

        var keys = before.Keys.Union(after.Keys, StringComparer.OrdinalIgnoreCase).ToList();

        foreach (var key in keys)
        {
            before.TryGetValue(key, out var oldNode);
            after.TryGetValue(key, out var newNode);

            var oldText = NodeText(oldNode);
            var newText = NodeText(newNode);

            if (oldText == newText)
                continue;

            var changeType = oldText is null
                ? "Added"
                : newText is null
                    ? "Removed"
                    : "Modified";

            changes.Add(new AuditLogChangeDto
            {
                Property = key,
                PreviousValue = oldText,
                NewValue = newText,
                ChangeType = changeType
            });
        }

        return changes;
    }

    private static Dictionary<string, JsonNode?> ParseObject(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new Dictionary<string, JsonNode?>(StringComparer.OrdinalIgnoreCase);

        try
        {
            if (JsonNode.Parse(json) is JsonObject obj)
            {
                return obj.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
            }
        }
        catch (JsonException)
        {
            // Fall through: unstructured payloads are not diffable.
        }

        return new Dictionary<string, JsonNode?>(StringComparer.OrdinalIgnoreCase);
    }

    private static string? NodeText(JsonNode? node)
    {
        if (node is null)
            return null;

        if (node is JsonValue value)
        {
            if (value.TryGetValue<string>(out var text))
                return text;
            return value.ToJsonString();
        }

        return node.ToJsonString();
    }

    /// <summary>
    /// CSV cell escaping, including the OWASP formula-injection guard: a value
    /// starting with = + - @ TAB or CR is prefixed with a single quote so a
    /// spreadsheet treats it as text.
    /// </summary>
    /// <summary>Pure CSV escaping helper, exposed for unit tests.</summary>
    public static string Csv(string value)
    {
        if (string.IsNullOrEmpty(value))
            return "\"\"";

        var guarded = value[0] is '=' or '+' or '-' or '@' or '\t' or '\r'
            ? "'" + value
            : value;

        return "\"" + guarded.Replace("\"", "\"\"") + "\"";
    }
}
