using System.Collections.Concurrent;
using ONEERP.ERP.API.Data;
using ONEERP.ERP.API.Models;
using ONEERP.ERP.API.Repositories;
using ONEERP.Shared.Exceptions;
using ONEERP.Shared.Helpers;

namespace ONEERP.ERP.API.Services;

public interface IPasswordResetService
{
    Task ForgotPasswordAsync(string username, string newPassword);
    int ResendCooldownSeconds { get; }
}

/// <summary>
/// Direct (no-OTP) password reset. Requires knowing the username AND setting a
/// policy-compliant new password. Rate-limited per username to slow brute-force
/// attempts. Always responds generically so account existence is not revealed.
/// The password is never logged.
/// </summary>
public class PasswordResetService : IPasswordResetService
{
    public int ResendCooldownSeconds => 60;

    private static readonly ConcurrentDictionary<string, DateTime> LastAttemptAt =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly ITenantConnectionResolver _resolver;
    private readonly TenantAccessor _accessor;
    private readonly IUserRepository _userRepository;
    private readonly IRefreshTokenRepository _refreshTokenRepository;
    private readonly IAuditService _auditService;
    private readonly INotificationPublisher _notifications;

    public PasswordResetService(
        ITenantConnectionResolver resolver,
        TenantAccessor accessor,
        IUserRepository userRepository,
        IRefreshTokenRepository refreshTokenRepository,
        IAuditService auditService,
        INotificationPublisher notifications)
    {
        _resolver = resolver;
        _accessor = accessor;
        _userRepository = userRepository;
        _refreshTokenRepository = refreshTokenRepository;
        _auditService = auditService;
        _notifications = notifications;
    }

    public async Task ForgotPasswordAsync(string username, string newPassword)
    {
        // This shared username has no unambiguous tenant in the anonymous flow.
        if (string.Equals(username.Trim(), "oneerp", StringComparison.OrdinalIgnoreCase))
            return;
        // Rate limit per username regardless of whether the account exists,
        // so timing/response does not reveal account existence.
        if (LastAttemptAt.TryGetValue(username, out var last) &&
            DateTime.UtcNow - last < TimeSpan.FromSeconds(ResendCooldownSeconds))
        {
            throw new DomainException(
                $"Please wait {ResendCooldownSeconds} seconds before trying again.");
        }
        LastAttemptAt[username] = DateTime.UtcNow;

        var passwordErrors = PasswordPolicy.Validate(newPassword);
        if (passwordErrors.Count > 0)
            throw new DomainException(passwordErrors[0]);

        var tenantCode = await _resolver.ResolveTenantCodeByUsernameAsync(username);
        if (tenantCode is not null)
        {
            var tenant = await _resolver.ResolveTenantAsync(tenantCode);
            _accessor.TenantCode = tenant.TenantCode;
            _accessor.ConnectionString = tenant.ConnectionString;

            var user = await _userRepository.GetByUsernameAsync(username);
            if (user is not null)
            {
                var newHash = BCrypt.Net.BCrypt.HashPassword(newPassword);
                await _userRepository.UpdatePasswordAsync(user.UserId, newHash);

                // Revoke all existing sessions after a reset.
                await _refreshTokenRepository.RevokeAllForUserAsync(user.UserId);

                await _auditService.WriteAsync(
                    "User", user.UserId.ToString(), "ForgotPasswordReset", user.Username);

                // Anonymous request: the company comes from the resolved user,
                // and the recipient is that user only.
                var notice = NotificationFactory.PasswordChanged(
                    user.UserId, user.Username, DateTime.UtcNow);
                notice.CompanyId = user.CompanyId;
                await _notifications.PublishAsync(notice);
            }
        }

        // Unknown usernames fall through — same generic response for everyone.
    }
}
