using System.Data;
using System.Text;
using Dapper;
using ONEERP.ERP.API.Data;
using ONEERP.ERP.API.DTOs;
using ONEERP.ERP.API.Models;

namespace ONEERP.ERP.API.Repositories;

/// <summary>One product that has fallen to or below its reorder level.</summary>
public class StockAlertRow
{
    public long ProductId { get; set; }
    public string ProductCode { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public decimal AvailableQuantity { get; set; }
    public decimal ReorderLevel { get; set; }
}

public interface INotificationRepository
{
    /// <summary>
    /// Inserts one notification, or returns 0 when the DedupeKey was already
    /// published for this company. Callers must treat 0 as "already handled".
    /// </summary>
    Task<long> InsertAsync(Notification notification, CancellationToken cancellationToken = default);

    /// <summary>Creates the per-user inbox rows, honouring in-app preferences.</summary>
    Task<int> FanOutAsync(long notificationId, string notificationType,
        IReadOnlyCollection<int> userIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// Active company users allowed to receive notifications: holders of
    /// notifications.view plus super admins.
    /// </summary>
    Task<IReadOnlyList<int>> GetEligibleUserIdsAsync(long companyId, CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<NotificationListItemDto> Items, int TotalCount)> QueryAsync(
        NotificationScope scope, NotificationFilter filter, CancellationToken cancellationToken = default);

    /// <summary>Imports currently active platform announcements into this tenant inbox.</summary>
    Task SyncPlatformAnnouncementsAsync(long companyId, int currentUserId, CancellationToken cancellationToken = default);

    Task<NotificationListItemDto?> GetAsync(
        NotificationScope scope, long notificationId, CancellationToken cancellationToken = default);

    Task<NotificationSummaryDto> GetSummaryAsync(
        NotificationScope scope, CancellationToken cancellationToken = default);

    Task<bool> NotificationExistsForUserAsync(
        NotificationScope scope, long notificationId, CancellationToken cancellationToken = default);

    Task<int> MarkReadAsync(
        NotificationScope scope, long notificationId, CancellationToken cancellationToken = default);

    Task<int> MarkAllReadAsync(NotificationScope scope, CancellationToken cancellationToken = default);

    Task<int> ArchiveAsync(
        NotificationScope scope, long notificationId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NotificationPreference>> GetPreferencesAsync(
        int userId, CancellationToken cancellationToken = default);

    Task UpsertPreferencesAsync(
        int userId, IReadOnlyCollection<NotificationPreference> preferences, CancellationToken cancellationToken = default);

    /// <summary>
    /// Products among <paramref name="productIds"/> whose total available
    /// quantity is at or below their reorder level.
    /// </summary>
    Task<IReadOnlyList<StockAlertRow>> GetStockAlertsAsync(
        long companyId, IReadOnlyCollection<long> productIds, CancellationToken cancellationToken = default);
}

/// <summary>
/// Notification persistence. As with the rest of the ERP API, every query runs
/// against the current tenant's physical database, so cross-tenant reads are
/// impossible by construction. UserId always comes from the authenticated
/// principal, never from the query string.
/// </summary>
public class NotificationRepository : TenantRepositoryBase, INotificationRepository
{
    public NotificationRepository(
        ISqlHelper sql,
        TenantAccessor accessor,
        IPlatformDbConnectionFactory platformFactory)
        : base(sql, accessor, platformFactory)
    {
    }

    public async Task<long> InsertAsync(Notification notification, CancellationToken cancellationToken = default)
    {
        const string sql = @"
            INSERT INTO dbo.Notifications
                (CompanyId, BranchId, NotificationType, Title, Message, Severity,
                 SourceModule, EntityType, EntityId, DedupeKey, CreatedAt, ExpiresAt)
            OUTPUT CAST(INSERTED.NotificationId AS BIGINT)
            VALUES
                (@CompanyId, @BranchId, @NotificationType, @Title, @Message, @Severity,
                 @SourceModule, @EntityType, @EntityId, @DedupeKey, SYSUTCDATETIME(), @ExpiresAt);";

        using var connection = OpenTenant();
        try
        {
            return await Sql.ExecuteScalarAsync<long>(connection, sql, notification);
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number is 2601 or 2627)
        {
            // UX_Notifications_Company_Dedupe: this business event was already
            // published. Not an error — a retry must not create a duplicate.
            return 0;
        }
    }

    public async Task<int> FanOutAsync(
        long notificationId, string notificationType, IReadOnlyCollection<int> userIds,
        CancellationToken cancellationToken = default)
    {
        if (userIds.Count == 0) return 0;

        // A user with in-app delivery switched off for this type simply gets no
        // inbox row. The absence of a preference row means "enabled".
        const string sql = @"
            INSERT INTO dbo.UserNotifications (NotificationId, UserId, CreatedAt)
            SELECT @notificationId, u.UserId, SYSUTCDATETIME()
            FROM dbo.Users u
            LEFT JOIN dbo.NotificationPreferences p
                   ON p.UserId = u.UserId AND p.NotificationType = @notificationType
            WHERE u.UserId IN @userIds
              AND u.IsDeleted = 0
              AND ISNULL(p.InAppEnabled, 1) = 1
              AND NOT EXISTS (
                    SELECT 1 FROM dbo.UserNotifications existing
                    WHERE existing.NotificationId = @notificationId
                      AND existing.UserId = u.UserId);";

        using var connection = OpenTenant();
        return await Sql.ExecuteAsync(connection, sql,
            new { notificationId, notificationType, userIds = userIds.ToArray() });
    }

    public async Task SyncPlatformAnnouncementsAsync(long companyId, int currentUserId, CancellationToken cancellationToken = default)
    {
        if (companyId <= 0 || string.IsNullOrWhiteSpace(Accessor.TenantCode)) return;

        const string platformSql = @"
            SELECT AnnouncementId, Title, Message, StartsAt, EndsAt
            FROM dbo.ServiceAnnouncements
            WHERE Status = N'Published'
              AND (TenantId IS NULL OR TenantId = (
                    SELECT TOP 1 TenantId FROM dbo.Tenants WHERE TenantCode = @tenantCode))
              AND (StartsAt IS NULL OR StartsAt <= SYSUTCDATETIME())
              AND (EndsAt IS NULL OR EndsAt > SYSUTCDATETIME());";

        using var platform = PlatformFactory.CreatePlatformConnection();
        var announcements = await Sql.QueryAsync<PlatformAnnouncementRow>(platform, platformSql,
            new { tenantCode = Accessor.TenantCode });
        if (!announcements.Any()) return;

        var recipients = (await GetEligibleUserIdsAsync(companyId, cancellationToken))
            .Append(currentUserId)
            .Where(id => id > 0)
            .Distinct()
            .ToArray();
        if (recipients.Length == 0) return;

        foreach (var announcement in announcements)
        {
            var notificationId = await InsertAsync(new Notification
            {
                CompanyId = companyId,
                NotificationType = NotificationTypes.PlatformAnnouncement,
                Title = announcement.Title ?? "Platform announcement",
                Message = announcement.Message ?? string.Empty,
                Severity = NotificationSeverities.Info,
                SourceModule = NotificationModules.System,
                EntityType = "ServiceAnnouncement",
                EntityId = announcement.AnnouncementId.ToString(),
                DedupeKey = $"platform.announcement:{announcement.AnnouncementId}"
            }, cancellationToken);

            if (notificationId > 0)
                await FanOutAsync(notificationId, NotificationTypes.PlatformAnnouncement, recipients, cancellationToken);
        }
    }

    private sealed class PlatformAnnouncementRow
    {
        public long AnnouncementId { get; set; }
        public string? Title { get; set; }
        public string? Message { get; set; }
        public DateTime? StartsAt { get; set; }
        public DateTime? EndsAt { get; set; }
    }

    public async Task<IReadOnlyList<int>> GetEligibleUserIdsAsync(
        long companyId, CancellationToken cancellationToken = default)
    {
        const string sql = @"
            SELECT DISTINCT u.UserId
            FROM dbo.Users u
            WHERE u.CompanyId = @companyId
              AND u.IsDeleted = 0
              AND u.Status = N'Active'
              AND (
                    u.IsSuperAdmin = 1
                    OR EXISTS (
                        SELECT 1
                        FROM dbo.UserRoles ur
                        JOIN dbo.RolePermissionsLegacy rp ON rp.RoleId = ur.RoleId
                        WHERE ur.UserId = u.UserId
                          AND rp.PermissionCode = N'notifications.view')
                  );";

        using var connection = OpenTenant();
        var rows = await Sql.QueryAsync<int>(connection, sql, new { companyId });
        return rows.ToList();
    }

    public async Task<(IReadOnlyList<NotificationListItemDto> Items, int TotalCount)> QueryAsync(
        NotificationScope scope, NotificationFilter filter, CancellationToken cancellationToken = default)
    {
        var parameters = new DynamicParameters();
        var where = BuildWhere(scope, filter, parameters);
        parameters.Add("@offset", (filter.Page - 1) * filter.PageSize);
        parameters.Add("@pageSize", filter.PageSize);

        var sql = $@"
            SELECT n.NotificationId          AS Id,
                   n.NotificationType,
                   n.Title,
                   n.Message,
                   n.Severity,
                   n.SourceModule,
                   n.EntityType,
                   n.EntityId,
                   n.BranchId,
                   n.CreatedAt               AS CreatedAtUtc,
                   n.ExpiresAt               AS ExpiresAtUtc,
                   un.IsRead,
                   un.ReadAt                 AS ReadAtUtc,
                   un.IsArchived
            FROM dbo.UserNotifications un
            JOIN dbo.Notifications n ON n.NotificationId = un.NotificationId
            {where}
            ORDER BY n.CreatedAt DESC, n.NotificationId DESC
            OFFSET @offset ROWS FETCH NEXT @pageSize ROWS ONLY;";

        using var connection = OpenTenant();
        var items = (await Sql.QueryAsync<NotificationListItemDto>(connection, sql, parameters)).ToList();
        var total = await Sql.ExecuteScalarAsync<int>(connection,
            $"SELECT COUNT(1) FROM dbo.UserNotifications un JOIN dbo.Notifications n ON n.NotificationId = un.NotificationId {where};",
            parameters);

        return (items, total);
    }

    public async Task<NotificationListItemDto?> GetAsync(
        NotificationScope scope, long notificationId, CancellationToken cancellationToken = default)
    {
        const string sql = @"
            SELECT n.NotificationId          AS Id,
                   n.NotificationType,
                   n.Title,
                   n.Message,
                   n.Severity,
                   n.SourceModule,
                   n.EntityType,
                   n.EntityId,
                   n.BranchId,
                   n.CreatedAt               AS CreatedAtUtc,
                   n.ExpiresAt               AS ExpiresAtUtc,
                   un.IsRead,
                   un.ReadAt                 AS ReadAtUtc,
                   un.IsArchived
            FROM dbo.UserNotifications un
            JOIN dbo.Notifications n ON n.NotificationId = un.NotificationId
            WHERE un.UserId = @userId AND un.NotificationId = @notificationId;";

        using var connection = OpenTenant();
        return await Sql.QuerySingleOrDefaultAsync<NotificationListItemDto>(connection, sql,
            new { userId = scope.UserId, notificationId });
    }

    public async Task<NotificationSummaryDto> GetSummaryAsync(
        NotificationScope scope, CancellationToken cancellationToken = default)
    {
        // Summary cards and the unread badge are always counted over the whole
        // inbox (archive state excepted), never over the current page.
        var parameters = new DynamicParameters();
        parameters.Add("@userId", scope.UserId);

        const string sql = @"
            SELECT COUNT(1) AS TotalCount,
                   COALESCE(SUM(CASE WHEN un.IsRead = 0 THEN 1 ELSE 0 END), 0) AS UnreadCount
            FROM dbo.UserNotifications un
            JOIN dbo.Notifications n ON n.NotificationId = un.NotificationId
            WHERE un.UserId = @userId
              AND un.IsArchived = 0
              AND (n.ExpiresAt IS NULL OR n.ExpiresAt > SYSUTCDATETIME());";

        using var connection = OpenTenant();
        var row = await Sql.QuerySingleOrDefaultAsync<NotificationSummaryDto>(connection, sql, parameters);
        return row ?? new NotificationSummaryDto();
    }

    public async Task<bool> NotificationExistsForUserAsync(
        NotificationScope scope, long notificationId, CancellationToken cancellationToken = default)
    {
        const string sql = @"
            SELECT COUNT(1) FROM dbo.UserNotifications
            WHERE UserId = @userId AND NotificationId = @notificationId;";

        using var connection = OpenTenant();
        var count = await Sql.ExecuteScalarAsync<int>(connection, sql,
            new { userId = scope.UserId, notificationId });
        return count > 0;
    }

    public async Task<int> MarkReadAsync(
        NotificationScope scope, long notificationId, CancellationToken cancellationToken = default)
    {
        const string sql = @"
            UPDATE dbo.UserNotifications
            SET IsRead = 1, ReadAt = SYSUTCDATETIME()
            WHERE UserId = @userId AND NotificationId = @notificationId AND IsRead = 0;";

        using var connection = OpenTenant();
        return await Sql.ExecuteAsync(connection, sql,
            new { userId = scope.UserId, notificationId });
    }

    public async Task<int> MarkAllReadAsync(
        NotificationScope scope, CancellationToken cancellationToken = default)
    {
        const string sql = @"
            UPDATE dbo.UserNotifications
            SET IsRead = 1, ReadAt = SYSUTCDATETIME()
            WHERE UserId = @userId AND IsRead = 0 AND IsArchived = 0;";

        using var connection = OpenTenant();
        return await Sql.ExecuteAsync(connection, sql, new { userId = scope.UserId });
    }

    public async Task<int> ArchiveAsync(
        NotificationScope scope, long notificationId, CancellationToken cancellationToken = default)
    {
        const string sql = @"
            UPDATE dbo.UserNotifications
            SET IsArchived = 1, IsRead = 1, ReadAt = COALESCE(ReadAt, SYSUTCDATETIME())
            WHERE UserId = @userId AND NotificationId = @notificationId AND IsArchived = 0;";

        using var connection = OpenTenant();
        return await Sql.ExecuteAsync(connection, sql,
            new { userId = scope.UserId, notificationId });
    }

    public async Task<IReadOnlyList<NotificationPreference>> GetPreferencesAsync(
        int userId, CancellationToken cancellationToken = default)
    {
        const string sql = @"
            SELECT UserId, NotificationType, InAppEnabled, EmailEnabled, SmsEnabled, UpdatedAt
            FROM dbo.NotificationPreferences
            WHERE UserId = @userId;";

        using var connection = OpenTenant();
        var rows = await Sql.QueryAsync<NotificationPreference>(connection, sql, new { userId });
        return rows.ToList();
    }

    public async Task UpsertPreferencesAsync(
        int userId, IReadOnlyCollection<NotificationPreference> preferences,
        CancellationToken cancellationToken = default)
    {
        if (preferences.Count == 0) return;

        const string sql = @"
            UPDATE dbo.NotificationPreferences
            SET InAppEnabled = @InAppEnabled,
                EmailEnabled = @EmailEnabled,
                SmsEnabled = @SmsEnabled,
                UpdatedAt = SYSUTCDATETIME()
            WHERE UserId = @UserId AND NotificationType = @NotificationType;

            IF @@ROWCOUNT = 0
                INSERT INTO dbo.NotificationPreferences
                    (UserId, NotificationType, InAppEnabled, EmailEnabled, SmsEnabled, UpdatedAt)
                VALUES
                    (@UserId, @NotificationType, @InAppEnabled, @EmailEnabled, @SmsEnabled, SYSUTCDATETIME());";

        using var connection = OpenTenant();
        foreach (var preference in preferences)
        {
            await Sql.ExecuteAsync(connection, sql, new
            {
                UserId = userId,
                preference.NotificationType,
                preference.InAppEnabled,
                preference.EmailEnabled,
                preference.SmsEnabled
            });
        }
    }

    public async Task<IReadOnlyList<StockAlertRow>> GetStockAlertsAsync(
        long companyId, IReadOnlyCollection<long> productIds, CancellationToken cancellationToken = default)
    {
        if (productIds.Count == 0) return Array.Empty<StockAlertRow>();

        // Mirrors the existing low-stock read model (available quantity summed
        // across warehouses, compared with Products.ReorderLevel) so the
        // notification and the Inventory screen agree on what "low" means.
        const string sql = @"
            SELECT p.Id              AS ProductId,
                   p.ProductCode,
                   p.ProductName,
                   ISNULL(s.Qty, 0)  AS AvailableQuantity,
                   p.ReorderLevel
            FROM dbo.Products p
            OUTER APPLY (
                SELECT SUM(x.AvailableQuantity) AS Qty
                FROM dbo.Stock x
                WHERE x.CompanyId = p.CompanyId AND x.ProductId = p.Id
            ) s
            WHERE p.CompanyId = @companyId
              AND p.IsActive = 1
              AND p.ReorderLevel IS NOT NULL
              AND p.Id IN @productIds
              AND ISNULL(s.Qty, 0) <= p.ReorderLevel;";

        using var connection = OpenTenant();
        var rows = await Sql.QueryAsync<StockAlertRow>(connection, sql,
            new { companyId, productIds = productIds.ToArray() });
        return rows.ToList();
    }

    /// <summary>
    /// Shared WHERE clause. Only literals are concatenated; every caller value
    /// is a bound parameter and the user/company scope is always applied.
    /// </summary>
    private static string BuildWhere(
        NotificationScope scope, NotificationFilter filter, DynamicParameters parameters)
    {
        var clauses = new List<string>
        {
            "un.UserId = @userId",
            "(n.ExpiresAt IS NULL OR n.ExpiresAt > SYSUTCDATETIME())"
        };

        parameters.Add("@userId", scope.UserId);

        if (!filter.IncludeArchived)
            clauses.Add("un.IsArchived = 0");

        if (filter.UnreadOnly)
            clauses.Add("un.IsRead = 0");

        if (!string.IsNullOrWhiteSpace(filter.NotificationType))
        {
            clauses.Add("n.NotificationType = @notificationType");
            parameters.Add("@notificationType", filter.NotificationType);
        }

        if (!string.IsNullOrWhiteSpace(filter.Severity))
        {
            clauses.Add("n.Severity = @severity");
            parameters.Add("@severity", filter.Severity);
        }

        if (!string.IsNullOrWhiteSpace(filter.SourceModule))
        {
            clauses.Add("n.SourceModule = @sourceModule");
            parameters.Add("@sourceModule", filter.SourceModule);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            clauses.Add("(n.Title LIKE @search OR n.Message LIKE @search OR n.EntityId LIKE @search)");
            parameters.Add("@search", "%" + EscapeLike(filter.Search) + "%");
        }

        if (filter.FromUtc.HasValue)
        {
            clauses.Add("n.CreatedAt >= @fromUtc");
            parameters.Add("@fromUtc", filter.FromUtc.Value);
        }

        if (filter.ToUtc.HasValue)
        {
            clauses.Add("n.CreatedAt < @toUtc");
            parameters.Add("@toUtc", filter.ToUtc.Value);
        }

        return "WHERE " + string.Join(" AND ", clauses);
    }

    /// <summary>Escapes LIKE metacharacters so a search term stays a literal.</summary>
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
