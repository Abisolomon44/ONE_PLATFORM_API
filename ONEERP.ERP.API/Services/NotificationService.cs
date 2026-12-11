using ONEERP.ERP.API.DTOs;
using ONEERP.ERP.API.Models;
using ONEERP.ERP.API.Repositories;
using ONEERP.Shared.Exceptions;
using ONEERP.Shared.Models;

namespace ONEERP.ERP.API.Services;

/// <summary>
/// Write side of the notification module, injected into business services.
/// Publishing never throws: by the time it is called the business transaction
/// has already committed, so a notification failure must not surface as a
/// failed business operation.
/// </summary>
public interface INotificationPublisher
{
    Task PublishAsync(NotificationRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Publishes low/out-of-stock alerts for the given products. Called after a
    /// stock movement has committed.
    /// </summary>
    Task PublishStockAlertsAsync(
        long companyId, long? branchId, IReadOnlyCollection<long> productIds,
        CancellationToken cancellationToken = default);
}

/// <summary>Read side, scoped to the authenticated user's own inbox.</summary>
public interface INotificationService
{
    Task<PaginatedResult<NotificationListItemDto>> ListAsync(
        NotificationQueryRequest request, CancellationToken cancellationToken = default);

    Task<NotificationDetailDto> GetAsync(long id, CancellationToken cancellationToken = default);

    Task<NotificationSummaryDto> GetSummaryAsync(CancellationToken cancellationToken = default);

    Task<int> GetUnreadCountAsync(CancellationToken cancellationToken = default);

    Task MarkReadAsync(long id, CancellationToken cancellationToken = default);

    Task<int> MarkAllReadAsync(CancellationToken cancellationToken = default);

    Task ArchiveAsync(long id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NotificationPreferenceDto>> GetPreferencesAsync(CancellationToken cancellationToken = default);

    NotificationChannelsDto GetChannels();

    Task UpdatePreferencesAsync(
        UpdateNotificationPreferencesRequest request, CancellationToken cancellationToken = default);

    IReadOnlyList<NotificationTypeDto> GetTypes();
}

public class NotificationService : INotificationService, INotificationPublisher
{
    private const int DefaultPageSize = 20;
    private const int MaxPageSize = 100;
    private const int MaxSearchLength = 200;
    private const int MaxTitleLength = 200;
    private const int MaxMessageLength = 1000;
    private const int MaxEntityIdLength = 50;
    private const int MaxDedupeKeyLength = 200;

    private readonly INotificationRepository _repository;
    private readonly ICurrentUser _currentUser;
    private readonly ILogger<NotificationService> _logger;

    public NotificationService(
        INotificationRepository repository,
        ICurrentUser currentUser,
        ILogger<NotificationService> logger)
    {
        _repository = repository;
        _currentUser = currentUser;
        _logger = logger;
    }

    // =====================================================================
    // Publish
    // =====================================================================

    public async Task PublishAsync(NotificationRequest request, CancellationToken cancellationToken = default)
    {
        try
        {
            if (request is null) return;

            if (!NotificationTypes.IsSupported(request.NotificationType))
            {
                _logger.LogWarning(
                    "Notification type '{Type}' is not in the supported catalogue; nothing was published.",
                    request.NotificationType);
                return;
            }

            var companyId = request.CompanyId > 0 ? request.CompanyId : TryCurrentCompanyId();
            if (companyId <= 0)
            {
                _logger.LogWarning(
                    "Notification '{Type}' has no resolvable company and was not published.",
                    request.NotificationType);
                return;
            }

            var notification = new Notification
            {
                CompanyId = companyId,
                BranchId = request.BranchId,
                NotificationType = request.NotificationType.Trim(),
                Title = Trim(request.Title, MaxTitleLength) ?? NotificationCatalogue.LabelFor(request.NotificationType),
                Message = Trim(request.Message, MaxMessageLength) ?? string.Empty,
                Severity = NotificationSeverities.Normalize(request.Severity)
                           ?? NotificationCatalogue.SeverityFor(request.NotificationType),
                SourceModule = NotificationCatalogue.ModuleFor(request.NotificationType),
                EntityType = Trim(request.EntityType, 60),
                EntityId = Trim(request.EntityId, MaxEntityIdLength),
                DedupeKey = Trim(request.DedupeKey, MaxDedupeKeyLength),
                ExpiresAt = request.ExpiresAtUtc
            };

            var notificationId = await _repository.InsertAsync(notification, cancellationToken);
            if (notificationId <= 0)
            {
                // Same dedupe key: this business event was already announced.
                return;
            }

            var recipients = request.RecipientUserIds?.Distinct().ToArray()
                             ?? (await _repository.GetEligibleUserIdsAsync(companyId, cancellationToken)).ToArray();

            if (recipients.Length == 0) return;

            await _repository.FanOutAsync(notificationId, notification.NotificationType, recipients, cancellationToken);
        }
        catch (Exception ex)
        {
            // Deliberately swallowed (and logged): the business change has
            // already committed, and losing the notification must never turn a
            // successful sale, purchase or stock post into a failed request.
            _logger.LogWarning(ex,
                "Failed to publish notification '{Type}' for company {CompanyId}.",
                request?.NotificationType, request?.CompanyId);
        }
    }

    public async Task PublishStockAlertsAsync(
        long companyId, long? branchId, IReadOnlyCollection<long> productIds,
        CancellationToken cancellationToken = default)
    {
        if (productIds is null || productIds.Count == 0) return;

        try
        {
            var alerts = await _repository.GetStockAlertsAsync(companyId, productIds, cancellationToken);
            foreach (var alert in alerts)
            {
                await PublishAsync(
                    NotificationFactory.StockAlert(
                        companyId, branchId, alert.ProductId, alert.ProductCode, alert.ProductName,
                        alert.AvailableQuantity, alert.ReorderLevel, DateTime.UtcNow),
                    cancellationToken);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Failed to evaluate stock alerts for company {CompanyId}.", companyId);
        }
    }

    // =====================================================================
    // Read
    // =====================================================================

    public async Task<PaginatedResult<NotificationListItemDto>> ListAsync(
        NotificationQueryRequest request, CancellationToken cancellationToken = default)
    {
        await SyncPlatformAnnouncementsAsync(cancellationToken);
        var filter = Normalize(request);
        var scope = BuildScope();

        var (items, total) = await _repository.QueryAsync(scope, filter, cancellationToken);

        return new PaginatedResult<NotificationListItemDto>
        {
            Items = items.ToList(),
            TotalCount = total,
            PageNumber = filter.Page,
            PageSize = filter.PageSize
        };
    }

    public async Task<NotificationDetailDto> GetAsync(long id, CancellationToken cancellationToken = default)
    {
        await SyncPlatformAnnouncementsAsync(cancellationToken);
        if (id <= 0)
            throw new NotFoundException("Notification was not found.");

        var row = await _repository.GetAsync(BuildScope(), id, cancellationToken)
                  ?? throw new NotFoundException("Notification was not found.");

        return new NotificationDetailDto
        {
            Id = row.Id,
            NotificationType = row.NotificationType,
            Title = row.Title,
            Message = row.Message,
            Severity = row.Severity,
            SourceModule = row.SourceModule,
            EntityType = row.EntityType,
            EntityId = row.EntityId,
            BranchId = row.BranchId,
            CreatedAtUtc = row.CreatedAtUtc,
            ExpiresAtUtc = row.ExpiresAtUtc,
            IsRead = row.IsRead,
            ReadAtUtc = row.ReadAtUtc,
            IsArchived = row.IsArchived
        };
    }

    public async Task<NotificationSummaryDto> GetSummaryAsync(CancellationToken cancellationToken = default)
    {
        await SyncPlatformAnnouncementsAsync(cancellationToken);
        return await _repository.GetSummaryAsync(BuildScope(), cancellationToken);
    }

    public async Task<int> GetUnreadCountAsync(CancellationToken cancellationToken = default)
    {
        await SyncPlatformAnnouncementsAsync(cancellationToken);
        return (await _repository.GetSummaryAsync(BuildScope(), cancellationToken)).UnreadCount;
    }

    private async Task SyncPlatformAnnouncementsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _repository.SyncPlatformAnnouncementsAsync(_currentUser.CompanyId, _currentUser.UserId, cancellationToken);
        }
        catch (Exception ex)
        {
            // A platform database outage must not make the tenant inbox fail.
            _logger.LogWarning(ex, "Failed to sync platform announcements for tenant {TenantCode}.",
                _currentUser.TenantCode);
        }
    }

    public async Task MarkReadAsync(long id, CancellationToken cancellationToken = default)
    {
        var scope = BuildScope();
        await EnsureInInboxAsync(scope, id, cancellationToken);

        // Idempotent: marking an already-read notification is not an error.
        await _repository.MarkReadAsync(scope, id, cancellationToken);
    }

    public Task<int> MarkAllReadAsync(CancellationToken cancellationToken = default)
        => _repository.MarkAllReadAsync(BuildScope(), cancellationToken);

    public async Task ArchiveAsync(long id, CancellationToken cancellationToken = default)
    {
        var scope = BuildScope();
        await EnsureInInboxAsync(scope, id, cancellationToken);

        await _repository.ArchiveAsync(scope, id, cancellationToken);
    }

    // =====================================================================
    // Preferences
    // =====================================================================

    public NotificationChannelsDto GetChannels() => new()
    {
        InApp = NotificationChannels.InAppConfigured,
        Email = NotificationChannels.EmailConfigured,
        Sms = NotificationChannels.SmsConfigured
    };

    public async Task<IReadOnlyList<NotificationPreferenceDto>> GetPreferencesAsync(
        CancellationToken cancellationToken = default)
    {
        var userId = _currentUser.UserId;
        var stored = (await _repository.GetPreferencesAsync(userId, cancellationToken))
            .ToDictionary(p => p.NotificationType, StringComparer.OrdinalIgnoreCase);

        return NotificationCatalogue.All.Select(type =>
        {
            stored.TryGetValue(type.Type, out var row);

            return new NotificationPreferenceDto
            {
                NotificationType = type.Type,
                Label = type.Label,
                SourceModule = type.SourceModule,
                // In-app is the only configured channel, and an absent row
                // means "enabled" (matches the fan-out rule).
                InAppEnabled = row?.InAppEnabled ?? true,
                // Unconfigured channels are always reported as off, whatever
                // happens to be stored, so the UI can never imply delivery.
                EmailEnabled = NotificationChannels.EmailConfigured && (row?.EmailEnabled ?? false),
                SmsEnabled = NotificationChannels.SmsConfigured && (row?.SmsEnabled ?? false),
                UpdatedAtUtc = row?.UpdatedAt
            };
        }).ToList();
    }

    public async Task UpdatePreferencesAsync(
        UpdateNotificationPreferencesRequest request, CancellationToken cancellationToken = default)
    {
        if (request?.Preferences is null || request.Preferences.Count == 0)
            throw new DomainException("At least one preference is required.", 400);

        var userId = _currentUser.UserId;
        var rows = new List<NotificationPreference>();

        foreach (var input in request.Preferences)
        {
            var type = NotificationCatalogue.Find(input.NotificationType);
            if (type is null)
                throw new DomainException($"'{input.NotificationType}' is not a supported notification type.", 400);

            rows.Add(new NotificationPreference
            {
                UserId = userId,
                NotificationType = type.Type,
                InAppEnabled = input.InAppEnabled,
                // A disabled channel can never be switched on through the API.
                EmailEnabled = NotificationChannels.EmailConfigured && input.EmailEnabled,
                SmsEnabled = NotificationChannels.SmsConfigured && input.SmsEnabled
            });
        }

        await _repository.UpsertPreferencesAsync(userId, rows, cancellationToken);
    }

    public IReadOnlyList<NotificationTypeDto> GetTypes()
        => NotificationCatalogue.All
            .Select(t => new NotificationTypeDto
            {
                NotificationType = t.Type,
                Label = t.Label,
                SourceModule = t.SourceModule,
                DefaultSeverity = t.DefaultSeverity
            })
            .ToList();

    // =====================================================================
    // Helpers
    // =====================================================================

    /// <summary>
    /// Inbox scope is derived exclusively from the JWT: a caller cannot ask for
    /// another user's notifications.
    /// </summary>
    private NotificationScope BuildScope() => new()
    {
        UserId = _currentUser.UserId,
        CompanyId = _currentUser.CompanyId
    };

    private async Task EnsureInInboxAsync(
        NotificationScope scope, long id, CancellationToken cancellationToken)
    {
        if (id <= 0)
            throw new NotFoundException("Notification was not found.");

        if (!await _repository.NotificationExistsForUserAsync(scope, id, cancellationToken))
            throw new NotFoundException("Notification was not found.");
    }

    private int TryCurrentCompanyId()
    {
        try
        {
            return _currentUser.CompanyId;
        }
        catch (UnauthorizedAccess)
        {
            return 0;
        }
    }

    /// <summary>Pure validation helper, exposed for unit tests.</summary>
    public static NotificationFilter Normalize(NotificationQueryRequest? request)
    {
        request ??= new NotificationQueryRequest();

        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize is < 1 or > MaxPageSize ? DefaultPageSize : request.PageSize;

        var from = request.FromUtc?.ToUniversalTime();
        var to = request.ToUtc?.ToUniversalTime();

        if (from.HasValue && to.HasValue && to < from)
            throw new DomainException("'toUtc' must not precede 'fromUtc'.", 400);

        string? type = null;
        if (!string.IsNullOrWhiteSpace(request.NotificationType))
        {
            type = NotificationCatalogue.Find(request.NotificationType)?.Type
                   ?? throw new DomainException(
                       $"'{request.NotificationType}' is not a supported notification type.", 400);
        }

        string? severity = null;
        if (!string.IsNullOrWhiteSpace(request.Severity))
        {
            severity = NotificationSeverities.Normalize(request.Severity)
                       ?? throw new DomainException(
                           "'severity' must be Info, Success, Warning or Critical.", 400);
        }

        string? module = null;
        if (!string.IsNullOrWhiteSpace(request.SourceModule))
        {
            module = NotificationModules.All.FirstOrDefault(m =>
                         string.Equals(m, request.SourceModule.Trim(), StringComparison.OrdinalIgnoreCase))
                     ?? throw new DomainException(
                         "'sourceModule' is not a supported notification module.", 400);
        }

        return new NotificationFilter
        {
            Page = page,
            PageSize = pageSize,
            UnreadOnly = request.UnreadOnly,
            IncludeArchived = request.IncludeArchived,
            NotificationType = type,
            Severity = severity,
            SourceModule = module,
            Search = Bound(request.Search, MaxSearchLength),
            FromUtc = from,
            ToUtc = to
        };
    }

    private static string? Bound(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    private static string? Trim(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}
